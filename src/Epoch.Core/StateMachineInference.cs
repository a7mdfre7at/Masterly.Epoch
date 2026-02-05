using System.Text.Json;

namespace Epoch.Core;

/// <summary>
/// Automatically infers entity state machines from observed transition history.
/// Discovers states, transitions, frequencies, and detects violations against
/// the inferred or user-defined state machine.
/// </summary>
public sealed class StateMachineInferenceEngine(IStateChangeStore store)
{
    /// <summary>Infer a state machine from all observed transitions of an entity type.</summary>
    public async Task<InferredStateMachine> InferAsync(
        string entityType, string propertyName,
        IReadOnlyList<string> entityIds, CancellationToken ct = default)
    {
        Dictionary<string, int> stateCounts = [];
        Dictionary<(string From, string To), int> transitionCounts = [];
        string? initialState = null;
        HashSet<string> terminalStates = [];
        int totalEntities = 0;

        foreach (string entityId in entityIds)
        {
            IReadOnlyList<StateChangeEvent> events = await store.GetByEntityAsync(entityType, entityId, ct);
            if (events.Count == 0) continue;

            totalEntities++;
            List<string> states = ExtractStateSequence(events, propertyName);

            if (states.Count > 0)
            {
                initialState ??= states[0];

                // Count initial state
                stateCounts.TryGetValue(states[0], out int initCount);
                stateCounts[states[0]] = initCount + 1;

                for (int i = 1; i < states.Count; i++)
                {
                    string from = states[i - 1];
                    string to = states[i];

                    if (from == to) continue;

                    stateCounts.TryGetValue(to, out int stateCount);
                    stateCounts[to] = stateCount + 1;

                    var key = (from, to);
                    transitionCounts.TryGetValue(key, out int transCount);
                    transitionCounts[key] = transCount + 1;
                }

                // Last state might be terminal
                string lastState = states[^1];
                bool hasDeleted = events.Any(e => e.ChangeType == ChangeType.Deleted);
                if (hasDeleted)
                    terminalStates.Add(lastState);
            }
        }

        // Build transition probabilities
        Dictionary<string, int> fromStateTotals = [];
        foreach (var ((from, _), count) in transitionCounts)
        {
            fromStateTotals.TryGetValue(from, out int total);
            fromStateTotals[from] = total + count;
        }

        List<StateTransition> transitions = transitionCounts
            .Select(kvp => new StateTransition
            {
                From = kvp.Key.From,
                To = kvp.Key.To,
                ObservedCount = kvp.Value,
                Probability = fromStateTotals.TryGetValue(kvp.Key.From, out int total)
                    ? Math.Round((double)kvp.Value / total, 4)
                    : 0
            })
            .OrderByDescending(t => t.ObservedCount)
            .ToList();

        // Identify states with no outgoing transitions as potential terminal states
        HashSet<string> allStates = [.. stateCounts.Keys];
        HashSet<string> statesWithOutgoing = [.. transitionCounts.Keys.Select(k => k.From)];
        foreach (string state in allStates.Except(statesWithOutgoing))
            terminalStates.Add(state);

        return new InferredStateMachine
        {
            EntityType = entityType,
            PropertyName = propertyName,
            States = allStates.Select(s => new InferredState
            {
                Name = s,
                ObservedCount = stateCounts.GetValueOrDefault(s),
                IsInitial = s == initialState,
                IsTerminal = terminalStates.Contains(s)
            }).OrderByDescending(s => s.ObservedCount).ToList(),
            Transitions = transitions,
            TotalEntitiesAnalyzed = totalEntities,
            InferredAt = DateTime.UtcNow
        };
    }

    /// <summary>Validate a sequence of events against an inferred or defined state machine.</summary>
    public async Task<IReadOnlyList<StateMachineViolation>> ValidateAsync(
        string entityType, string entityId, string propertyName,
        InferredStateMachine stateMachine, CancellationToken ct = default)
    {
        IReadOnlyList<StateChangeEvent> events = await store.GetByEntityAsync(entityType, entityId, ct);
        List<string> states = ExtractStateSequence(events, propertyName);
        List<StateMachineViolation> violations = [];

        HashSet<(string From, string To)> validTransitions =
            [.. stateMachine.Transitions.Select(t => (t.From, t.To))];

        for (int i = 1; i < states.Count; i++)
        {
            string from = states[i - 1];
            string to = states[i];

            if (from == to) continue;

            if (!validTransitions.Contains((from, to)))
            {
                violations.Add(new StateMachineViolation
                {
                    FromState = from,
                    ToState = to,
                    EventId = events[i].Id,
                    OccurredAt = events[i].OccurredAt,
                    Description = $"Unexpected transition: '{from}' -> '{to}' is not part of the inferred state machine"
                });
            }
        }

        return violations;
    }

    /// <summary>Generate a Mermaid state diagram from the inferred state machine.</summary>
    public static string ToMermaidDiagram(InferredStateMachine machine)
    {
        List<string> lines = ["stateDiagram-v2"];

        foreach (InferredState state in machine.States.Where(s => s.IsInitial))
            lines.Add($"    [*] --> {Sanitize(state.Name)}");

        foreach (StateTransition t in machine.Transitions)
        {
            string label = $"{t.ObservedCount}x ({t.Probability:P0})";
            lines.Add($"    {Sanitize(t.From)} --> {Sanitize(t.To)} : {label}");
        }

        foreach (InferredState state in machine.States.Where(s => s.IsTerminal))
            lines.Add($"    {Sanitize(state.Name)} --> [*]");

        return string.Join("\n", lines);
    }

    /// <summary>Generate a DOT graph from the inferred state machine.</summary>
    public static string ToDotGraph(InferredStateMachine machine)
    {
        List<string> lines =
        [
            "digraph StateMachine {",
            "    rankdir=LR;",
            "    node [shape=rectangle, style=rounded];",
            ""
        ];

        foreach (InferredState state in machine.States)
        {
            string shape = state.IsTerminal ? "doublecircle" : "rectangle";
            string color = state.IsInitial ? ", fillcolor=lightblue, style=\"rounded,filled\"" : ", style=rounded";
            lines.Add($"    \"{state.Name}\" [shape={shape}{color}, label=\"{state.Name}\\n({state.ObservedCount}x)\"];");
        }

        lines.Add("");

        foreach (StateTransition t in machine.Transitions)
        {
            lines.Add($"    \"{t.From}\" -> \"{t.To}\" [label=\"{t.ObservedCount}x\\n{t.Probability:P0}\"];");
        }

        lines.Add("}");
        return string.Join("\n", lines);
    }

    private static List<string> ExtractStateSequence(
        IReadOnlyList<StateChangeEvent> events, string propertyName)
    {
        List<string> states = [];

        foreach (StateChangeEvent evt in events.OrderBy(e => e.OccurredAt))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(evt.CurrentState);
                if (doc.RootElement.TryGetProperty(propertyName, out JsonElement el))
                    states.Add(el.ToString());
            }
            catch { /* skip malformed JSON */ }
        }

        return states;
    }

    private static string Sanitize(string name) => name.Replace(" ", "_").Replace("-", "_");
}

public sealed record InferredStateMachine
{
    public required string EntityType { get; init; }
    public required string PropertyName { get; init; }
    public required IReadOnlyList<InferredState> States { get; init; }
    public required IReadOnlyList<StateTransition> Transitions { get; init; }
    public required int TotalEntitiesAnalyzed { get; init; }
    public required DateTime InferredAt { get; init; }
}

public sealed record InferredState
{
    public required string Name { get; init; }
    public required int ObservedCount { get; init; }
    public required bool IsInitial { get; init; }
    public required bool IsTerminal { get; init; }
}

public sealed record StateTransition
{
    public required string From { get; init; }
    public required string To { get; init; }
    public required int ObservedCount { get; init; }
    public required double Probability { get; init; }
}

public sealed record StateMachineViolation
{
    public required string FromState { get; init; }
    public required string ToState { get; init; }
    public required Guid EventId { get; init; }
    public required DateTime OccurredAt { get; init; }
    public required string Description { get; init; }
}
