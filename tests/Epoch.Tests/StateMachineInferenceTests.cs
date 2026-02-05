using Epoch.Core;

namespace Epoch.Tests;

public class StateMachineInferenceTests
{
    [Fact]
    public async Task Infer_DiscoversStatesAndTransitions()
    {
        InMemoryStateChangeStore store = new();
        DateTime t = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        // Simulate order lifecycle: Pending -> Confirmed -> Shipped -> Delivered
        await store.StoreAsync([
            MakeEvent("Order", "1", ChangeType.Created, """{"Status":"Pending"}""", t),
            MakeEvent("Order", "1", ChangeType.Updated, """{"Status":"Confirmed"}""", t.AddMinutes(10)),
            MakeEvent("Order", "1", ChangeType.Updated, """{"Status":"Shipped"}""", t.AddMinutes(30)),
            MakeEvent("Order", "1", ChangeType.Updated, """{"Status":"Delivered"}""", t.AddHours(2))
        ]);

        // Second order: Pending -> Confirmed -> Cancelled
        await store.StoreAsync([
            MakeEvent("Order", "2", ChangeType.Created, """{"Status":"Pending"}""", t),
            MakeEvent("Order", "2", ChangeType.Updated, """{"Status":"Confirmed"}""", t.AddMinutes(5)),
            MakeEvent("Order", "2", ChangeType.Updated, """{"Status":"Cancelled"}""", t.AddMinutes(20)),
            MakeEvent("Order", "2", ChangeType.Deleted, "{}", t.AddMinutes(25))
        ]);

        StateMachineInferenceEngine engine = new(store);
        InferredStateMachine sm = await engine.InferAsync("Order", "Status", ["1", "2"]);

        Assert.Equal("Order", sm.EntityType);
        Assert.Equal("Status", sm.PropertyName);
        Assert.Equal(2, sm.TotalEntitiesAnalyzed);

        // Should have discovered: Pending, Confirmed, Shipped, Delivered, Cancelled
        Assert.Equal(5, sm.States.Count);

        // Pending should be initial
        Assert.Contains(sm.States, s => s.Name == "Pending" && s.IsInitial);

        // Delivered and Cancelled should be terminal
        Assert.Contains(sm.States, s => s.Name == "Delivered" && s.IsTerminal);
        Assert.Contains(sm.States, s => s.Name == "Cancelled" && s.IsTerminal);

        // Should have transitions
        Assert.Contains(sm.Transitions, t => t.From == "Pending" && t.To == "Confirmed");
        Assert.Contains(sm.Transitions, t => t.From == "Confirmed" && t.To == "Shipped");
        Assert.Contains(sm.Transitions, t => t.From == "Confirmed" && t.To == "Cancelled");
    }

    [Fact]
    public async Task Validate_DetectsIllegalTransition()
    {
        InMemoryStateChangeStore store = new();
        DateTime t = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        // First, build a state machine from normal orders
        await store.StoreAsync([
            MakeEvent("Order", "1", ChangeType.Created, """{"Status":"Pending"}""", t),
            MakeEvent("Order", "1", ChangeType.Updated, """{"Status":"Confirmed"}""", t.AddMinutes(10)),
            MakeEvent("Order", "1", ChangeType.Updated, """{"Status":"Shipped"}""", t.AddMinutes(20))
        ]);

        StateMachineInferenceEngine engine = new(store);
        InferredStateMachine sm = await engine.InferAsync("Order", "Status", ["1"]);

        // Now add a rogue order that goes Pending -> Shipped (skipping Confirmed)
        await store.StoreAsync([
            MakeEvent("Order", "3", ChangeType.Created, """{"Status":"Pending"}""", t),
            MakeEvent("Order", "3", ChangeType.Updated, """{"Status":"Shipped"}""", t.AddMinutes(1))
        ]);

        IReadOnlyList<StateMachineViolation> violations =
            await engine.ValidateAsync("Order", "3", "Status", sm);

        Assert.Single(violations);
        Assert.Equal("Pending", violations[0].FromState);
        Assert.Equal("Shipped", violations[0].ToState);
    }

    [Fact]
    public async Task ToMermaidDiagram_GeneratesValidMermaid()
    {
        InMemoryStateChangeStore store = new();
        DateTime t = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await store.StoreAsync([
            MakeEvent("Order", "1", ChangeType.Created, """{"Status":"Pending"}""", t),
            MakeEvent("Order", "1", ChangeType.Updated, """{"Status":"Confirmed"}""", t.AddMinutes(10))
        ]);

        StateMachineInferenceEngine engine = new(store);
        InferredStateMachine sm = await engine.InferAsync("Order", "Status", ["1"]);

        string mermaid = StateMachineInferenceEngine.ToMermaidDiagram(sm);

        Assert.Contains("stateDiagram-v2", mermaid);
        Assert.Contains("[*] --> Pending", mermaid);
        Assert.Contains("Pending --> Confirmed", mermaid);
    }

    [Fact]
    public async Task ToDotGraph_GeneratesValidDot()
    {
        InMemoryStateChangeStore store = new();
        DateTime t = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await store.StoreAsync([
            MakeEvent("Order", "1", ChangeType.Created, """{"Status":"Open"}""", t),
            MakeEvent("Order", "1", ChangeType.Updated, """{"Status":"Closed"}""", t.AddMinutes(10))
        ]);

        StateMachineInferenceEngine engine = new(store);
        InferredStateMachine sm = await engine.InferAsync("Order", "Status", ["1"]);

        string dot = StateMachineInferenceEngine.ToDotGraph(sm);

        Assert.Contains("digraph StateMachine", dot);
        Assert.Contains("\"Open\" -> \"Closed\"", dot);
    }

    [Fact]
    public async Task TransitionProbabilities_AreCorrect()
    {
        InMemoryStateChangeStore store = new();
        DateTime t = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        // 3 orders go Pending->Confirmed, 1 goes Pending->Cancelled
        for (int i = 1; i <= 3; i++)
        {
            await store.StoreAsync([
                MakeEvent("Order", i.ToString(), ChangeType.Created, """{"Status":"Pending"}""", t),
                MakeEvent("Order", i.ToString(), ChangeType.Updated, """{"Status":"Confirmed"}""", t.AddMinutes(10))
            ]);
        }
        await store.StoreAsync([
            MakeEvent("Order", "4", ChangeType.Created, """{"Status":"Pending"}""", t),
            MakeEvent("Order", "4", ChangeType.Updated, """{"Status":"Cancelled"}""", t.AddMinutes(10))
        ]);

        StateMachineInferenceEngine engine = new(store);
        InferredStateMachine sm = await engine.InferAsync("Order", "Status", ["1", "2", "3", "4"]);

        StateTransition? toConfirmed = sm.Transitions.FirstOrDefault(t => t.From == "Pending" && t.To == "Confirmed");
        StateTransition? toCancelled = sm.Transitions.FirstOrDefault(t => t.From == "Pending" && t.To == "Cancelled");

        Assert.NotNull(toConfirmed);
        Assert.NotNull(toCancelled);
        Assert.Equal(0.75, toConfirmed.Probability);
        Assert.Equal(0.25, toCancelled.Probability);
    }

    private static StateChangeEvent MakeEvent(
        string entityType, string entityId, ChangeType changeType, string state, DateTime at)
    {
        return new StateChangeEvent
        {
            Id = Guid.NewGuid(), EntityType = entityType, EntityId = entityId,
            ChangeType = changeType,
            PreviousState = changeType == ChangeType.Created ? null : "{}",
            CurrentState = state, ChangedProperties = "[]",
            OccurredAt = at
        };
    }
}
