using System.Text;
using System.Text.Json;

namespace Epoch.Core;

/// <summary>
/// Exports entity history and snapshots to various formats (JSON, CSV, JSON Lines)
/// for analysis, compliance, or integration with external tools.
/// </summary>
public sealed class SnapshotExporter(
    IStateChangeStore store,
    TimeTravelQueryEngine queryEngine)
{
    /// <summary>Export full entity history as structured JSON.</summary>
    public async Task<string> ExportEntityHistoryAsJsonAsync(
        string entityType, string entityId, ExportOptions? options = null, CancellationToken ct = default)
    {
        options ??= new ExportOptions();

        IReadOnlyList<StateChangeEvent> events = await store.GetByEntityAsync(entityType, entityId, ct);
        IReadOnlyList<TimelineEntry> timeline = await queryEngine.GetTimelineAsync(entityType, entityId, ct);

        EntityHistoryExport export = new()
        {
            EntityType = entityType,
            EntityId = entityId,
            ExportedAt = DateTime.UtcNow,
            TotalEvents = events.Count,
            Events = events.OrderBy(e => e.OccurredAt).Select(e => new EventExport
            {
                Id = e.Id,
                ChangeType = e.ChangeType.ToString(),
                PreviousState = options.IncludePreviousState ? e.PreviousState : null,
                CurrentState = e.CurrentState,
                ChangedProperties = e.ChangedProperties,
                OccurredAt = e.OccurredAt,
                CorrelationId = e.CorrelationId,
                CausationId = e.CausationId,
                UserId = options.IncludeUserInfo ? e.UserId : null,
                RequestId = e.RequestId
            }).ToList(),
            Timeline = timeline
        };

        return JsonSerializer.Serialize(export, new JsonSerializerOptions
        {
            WriteIndented = options.PrettyPrint,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
    }

    /// <summary>Export entity history as CSV for spreadsheet analysis.</summary>
    public async Task<string> ExportEntityHistoryAsCsvAsync(
        string entityType, string entityId, CancellationToken ct = default)
    {
        IReadOnlyList<StateChangeEvent> events = await store.GetByEntityAsync(entityType, entityId, ct);
        StringBuilder sb = new();

        sb.AppendLine("Id,EntityType,EntityId,ChangeType,OccurredAt,CorrelationId,UserId,ChangedProperties,CurrentState");

        foreach (StateChangeEvent e in events.OrderBy(e => e.OccurredAt))
        {
            sb.AppendLine(string.Join(",",
                CsvEscape(e.Id.ToString()),
                CsvEscape(e.EntityType),
                CsvEscape(e.EntityId),
                CsvEscape(e.ChangeType.ToString()),
                CsvEscape(e.OccurredAt.ToString("o")),
                CsvEscape(e.CorrelationId ?? ""),
                CsvEscape(e.UserId ?? ""),
                CsvEscape(e.ChangedProperties),
                CsvEscape(e.CurrentState)));
        }

        return sb.ToString();
    }

    /// <summary>Export as JSON Lines (one JSON object per line) for streaming/log analysis tools.</summary>
    public async Task<string> ExportAsJsonLinesAsync(
        string entityType, string entityId, CancellationToken ct = default)
    {
        IReadOnlyList<StateChangeEvent> events = await store.GetByEntityAsync(entityType, entityId, ct);
        StringBuilder sb = new();

        foreach (StateChangeEvent e in events.OrderBy(e => e.OccurredAt))
        {
            string line = JsonSerializer.Serialize(new
            {
                id = e.Id,
                entityType = e.EntityType,
                entityId = e.EntityId,
                changeType = e.ChangeType.ToString(),
                currentState = e.CurrentState,
                occurredAt = e.OccurredAt,
                correlationId = e.CorrelationId,
                userId = e.UserId
            });
            sb.AppendLine(line);
        }

        return sb.ToString();
    }

    /// <summary>Export an environment snapshot comparison as a report.</summary>
    public static string ExportEnvironmentDiffAsMarkdown(EnvironmentDiff diff)
    {
        StringBuilder sb = new();

        sb.AppendLine($"# Environment Diff Report");
        sb.AppendLine($"**From:** {diff.From:yyyy-MM-dd HH:mm:ss UTC}");
        sb.AppendLine($"**To:** {diff.To:yyyy-MM-dd HH:mm:ss UTC}");
        sb.AppendLine();
        sb.AppendLine($"| Metric | Count |");
        sb.AppendLine($"|--------|-------|");
        sb.AppendLine($"| Created | {diff.Created} |");
        sb.AppendLine($"| Modified | {diff.Modified} |");
        sb.AppendLine($"| Deleted | {diff.Deleted} |");
        sb.AppendLine();

        foreach (EntityStateDelta delta in diff.Deltas)
        {
            sb.AppendLine($"## {delta.EntityType} `{delta.EntityId}` — {delta.DeltaType}");

            if (delta.Diff is not null && delta.Diff.Entries.Count > 0)
            {
                sb.AppendLine("| Path | Operation | Old | New |");
                sb.AppendLine("|------|-----------|-----|-----|");
                foreach (JsonDiffEntry entry in delta.Diff.Entries)
                {
                    sb.AppendLine($"| `{entry.Path}` | {entry.Operation} | {entry.OldValue ?? "—"} | {entry.NewValue ?? "—"} |");
                }
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static string CsvEscape(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }
}

public sealed record ExportOptions
{
    public bool PrettyPrint { get; init; } = true;
    public bool IncludePreviousState { get; init; } = true;
    public bool IncludeUserInfo { get; init; } = true;
}

public sealed record EntityHistoryExport
{
    public required string EntityType { get; init; }
    public required string EntityId { get; init; }
    public required DateTime ExportedAt { get; init; }
    public required int TotalEvents { get; init; }
    public required IReadOnlyList<EventExport> Events { get; init; }
    public required IReadOnlyList<TimelineEntry> Timeline { get; init; }
}

public sealed record EventExport
{
    public required Guid Id { get; init; }
    public required string ChangeType { get; init; }
    public string? PreviousState { get; init; }
    public required string CurrentState { get; init; }
    public required string ChangedProperties { get; init; }
    public required DateTime OccurredAt { get; init; }
    public string? CorrelationId { get; init; }
    public string? CausationId { get; init; }
    public string? UserId { get; init; }
    public string? RequestId { get; init; }
}
