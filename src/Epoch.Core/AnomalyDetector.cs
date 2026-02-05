using System.Text.Json;

namespace Epoch.Core;

/// <summary>
/// Detects anomalies in state transitions using configurable rules,
/// statistical analysis, and pattern recognition.
/// </summary>
public sealed class AnomalyDetector
{
    private readonly List<IAnomalyRule> _rules = [];
    private readonly IStateChangeStore _store;

    public AnomalyDetector(IStateChangeStore store)
    {
        _store = store;
    }

    public AnomalyDetector AddRule(IAnomalyRule rule)
    {
        _rules.Add(rule);
        return this;
    }

    /// <summary>Analyze an entity's history for anomalies.</summary>
    public async Task<AnomalyReport> AnalyzeEntityAsync(
        string entityType, string entityId, CancellationToken ct = default)
    {
        IReadOnlyList<StateChangeEvent> rawEvents = await _store.GetByEntityAsync(entityType, entityId, ct);
        List<StateChangeEvent> events = rawEvents.OrderBy(e => e.OccurredAt).ToList();
        List<Anomaly> anomalies = [];

        for (int i = 0; i < events.Count; i++)
        {
            StateChangeEvent current = events[i];
            StateChangeEvent? previous = i > 0 ? events[i - 1] : null;

            AnomalyContext context = new()
            {
                Current = current,
                Previous = previous,
                AllEvents = events,
                EventIndex = i
            };

            foreach (IAnomalyRule rule in _rules)
            {
                Anomaly? anomaly = rule.Evaluate(context);
                if (anomaly is not null)
                    anomalies.Add(anomaly);
            }
        }

        return new AnomalyReport
        {
            EntityType = entityType,
            EntityId = entityId,
            Anomalies = anomalies,
            TotalEvents = events.Count,
            AnalyzedAt = DateTime.UtcNow,
            Severity = anomalies.Count == 0
                ? AnomalySeverity.None
                : anomalies.Max(a => a.Severity)
        };
    }

    /// <summary>Scan all entities of a given type for anomalies across a time range.</summary>
    public async Task<IReadOnlyList<AnomalyReport>> ScanAsync(
        string entityType, DateTime from, DateTime to,
        IReadOnlyList<string> entityIds, CancellationToken ct = default)
    {
        List<AnomalyReport> reports = [];
        foreach (string entityId in entityIds)
        {
            AnomalyReport report = await AnalyzeEntityAsync(entityType, entityId, ct);
            if (report.Anomalies.Count > 0)
                reports.Add(report);
        }
        return reports;
    }
}

public interface IAnomalyRule
{
    Anomaly? Evaluate(AnomalyContext context);
}

public sealed class AnomalyContext
{
    public required StateChangeEvent Current { get; init; }
    public StateChangeEvent? Previous { get; init; }
    public required IReadOnlyList<StateChangeEvent> AllEvents { get; init; }
    public required int EventIndex { get; init; }
}

public sealed record Anomaly
{
    public required string RuleName { get; init; }
    public required AnomalySeverity Severity { get; init; }
    public required string Description { get; init; }
    public required Guid EventId { get; init; }
    public required DateTime OccurredAt { get; init; }
    public Dictionary<string, string> Metadata { get; init; } = [];
}

public sealed record AnomalyReport
{
    public required string EntityType { get; init; }
    public required string EntityId { get; init; }
    public required IReadOnlyList<Anomaly> Anomalies { get; init; }
    public required int TotalEvents { get; init; }
    public required DateTime AnalyzedAt { get; init; }
    public required AnomalySeverity Severity { get; init; }
}

public enum AnomalySeverity
{
    None,
    Info,
    Warning,
    Critical
}

// ── Built-in anomaly rules ──────────────────────────────────────────

/// <summary>Detects forbidden state transitions (e.g., "Shipped" -> "Pending").</summary>
public sealed class ForbiddenTransitionRule : IAnomalyRule
{
    private readonly string _propertyName;
    private readonly HashSet<(string From, string To)> _forbidden;

    public ForbiddenTransitionRule(string propertyName, IEnumerable<(string From, string To)> forbidden)
    {
        _propertyName = propertyName;
        _forbidden = [.. forbidden];
    }

    public Anomaly? Evaluate(AnomalyContext context)
    {
        if (context.Previous is null || context.Current.ChangeType != ChangeType.Updated)
            return null;

        string? fromVal = ExtractProperty(context.Previous.CurrentState, _propertyName);
        string? toVal = ExtractProperty(context.Current.CurrentState, _propertyName);

        if (fromVal is null || toVal is null) return null;

        if (_forbidden.Contains((fromVal, toVal)))
        {
            return new Anomaly
            {
                RuleName = "ForbiddenTransition",
                Severity = AnomalySeverity.Critical,
                Description = $"Forbidden transition on '{_propertyName}': '{fromVal}' -> '{toVal}'",
                EventId = context.Current.Id,
                OccurredAt = context.Current.OccurredAt,
                Metadata = new()
                {
                    ["Property"] = _propertyName,
                    ["FromValue"] = fromVal,
                    ["ToValue"] = toVal
                }
            };
        }

        return null;
    }

    private static string? ExtractProperty(string json, string property)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty(property, out JsonElement el) ? el.ToString() : null;
        }
        catch { return null; }
    }
}

/// <summary>Detects rapid-fire changes (too many changes in a short window).</summary>
public sealed class RapidChangeRule : IAnomalyRule
{
    private readonly TimeSpan _window;
    private readonly int _maxChanges;

    public RapidChangeRule(TimeSpan window, int maxChanges)
    {
        _window = window;
        _maxChanges = maxChanges;
    }

    public Anomaly? Evaluate(AnomalyContext context)
    {
        int recentCount = context.AllEvents
            .Count(e => e.OccurredAt >= context.Current.OccurredAt - _window
                     && e.OccurredAt <= context.Current.OccurredAt);

        if (recentCount > _maxChanges)
        {
            return new Anomaly
            {
                RuleName = "RapidChange",
                Severity = AnomalySeverity.Warning,
                Description = $"{recentCount} changes in {_window.TotalSeconds}s window (max: {_maxChanges})",
                EventId = context.Current.Id,
                OccurredAt = context.Current.OccurredAt,
                Metadata = new()
                {
                    ["Count"] = recentCount.ToString(),
                    ["WindowSeconds"] = _window.TotalSeconds.ToString(),
                    ["Threshold"] = _maxChanges.ToString()
                }
            };
        }

        return null;
    }
}

/// <summary>Detects numeric property values outside expected bounds.</summary>
public sealed class ValueBoundsRule : IAnomalyRule
{
    private readonly string _propertyName;
    private readonly double? _min;
    private readonly double? _max;

    public ValueBoundsRule(string propertyName, double? min = null, double? max = null)
    {
        _propertyName = propertyName;
        _min = min;
        _max = max;
    }

    public Anomaly? Evaluate(AnomalyContext context)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(context.Current.CurrentState);
            if (!doc.RootElement.TryGetProperty(_propertyName, out JsonElement el))
                return null;

            if (!el.TryGetDouble(out double value))
                return null;

            if ((_min.HasValue && value < _min.Value) || (_max.HasValue && value > _max.Value))
            {
                return new Anomaly
                {
                    RuleName = "ValueOutOfBounds",
                    Severity = AnomalySeverity.Warning,
                    Description = $"'{_propertyName}' = {value} is out of bounds [{_min?.ToString() ?? "-∞"}, {_max?.ToString() ?? "∞"}]",
                    EventId = context.Current.Id,
                    OccurredAt = context.Current.OccurredAt,
                    Metadata = new()
                    {
                        ["Property"] = _propertyName,
                        ["Value"] = value.ToString(),
                        ["Min"] = _min?.ToString() ?? "",
                        ["Max"] = _max?.ToString() ?? ""
                    }
                };
            }
        }
        catch { /* not a valid JSON or property doesn't exist */ }

        return null;
    }
}

/// <summary>Detects changes occurring outside expected time windows (e.g., business hours).</summary>
public sealed class OffHoursChangeRule : IAnomalyRule
{
    private readonly TimeOnly _startHour;
    private readonly TimeOnly _endHour;

    public OffHoursChangeRule(TimeOnly businessStart, TimeOnly businessEnd)
    {
        _startHour = businessStart;
        _endHour = businessEnd;
    }

    public Anomaly? Evaluate(AnomalyContext context)
    {
        TimeOnly eventTime = TimeOnly.FromDateTime(context.Current.OccurredAt);

        bool isBusinessHours = _startHour <= _endHour
            ? eventTime >= _startHour && eventTime <= _endHour
            : eventTime >= _startHour || eventTime <= _endHour;

        if (!isBusinessHours)
        {
            return new Anomaly
            {
                RuleName = "OffHoursChange",
                Severity = AnomalySeverity.Info,
                Description = $"State change at {eventTime} is outside business hours ({_startHour}-{_endHour})",
                EventId = context.Current.Id,
                OccurredAt = context.Current.OccurredAt,
                Metadata = new()
                {
                    ["EventTime"] = eventTime.ToString(),
                    ["BusinessStart"] = _startHour.ToString(),
                    ["BusinessEnd"] = _endHour.ToString()
                }
            };
        }

        return null;
    }
}

/// <summary>Detects phantom deletions (entity deleted without expected prior state).</summary>
public sealed class PhantomDeleteRule : IAnomalyRule
{
    private readonly HashSet<string> _requiredPreDeleteStates;
    private readonly string _statusProperty;

    public PhantomDeleteRule(string statusProperty, IEnumerable<string> validPreDeleteStates)
    {
        _statusProperty = statusProperty;
        _requiredPreDeleteStates = [.. validPreDeleteStates];
    }

    public Anomaly? Evaluate(AnomalyContext context)
    {
        if (context.Current.ChangeType != ChangeType.Deleted || context.Previous is null)
            return null;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(context.Previous.CurrentState);
            if (doc.RootElement.TryGetProperty(_statusProperty, out JsonElement el))
            {
                string status = el.ToString();
                if (!_requiredPreDeleteStates.Contains(status))
                {
                    return new Anomaly
                    {
                        RuleName = "PhantomDelete",
                        Severity = AnomalySeverity.Critical,
                        Description = $"Entity deleted from unexpected state '{status}'. Expected one of: {string.Join(", ", _requiredPreDeleteStates)}",
                        EventId = context.Current.Id,
                        OccurredAt = context.Current.OccurredAt,
                        Metadata = new()
                        {
                            ["PreDeleteStatus"] = status,
                            ["ValidStates"] = string.Join(",", _requiredPreDeleteStates)
                        }
                    };
                }
            }
        }
        catch { /* ignore parse errors */ }

        return null;
    }
}
