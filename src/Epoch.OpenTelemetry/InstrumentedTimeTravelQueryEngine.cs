using System.Diagnostics;
using Epoch.Core;

namespace Epoch.OpenTelemetry;

/// <summary>
/// Decorates TimeTravelQueryEngine with OpenTelemetry spans
/// for distributed tracing visibility.
/// </summary>
public sealed class InstrumentedTimeTravelQueryEngine(TimeTravelQueryEngine inner)
{
    public async Task<PointInTimeSnapshot?> GetStateAtAsync(
        string entityType, string entityId, DateTime pointInTime, CancellationToken ct = default)
    {
        using Activity? activity = EpochActivitySource.StartPointInTimeQuery(entityType, entityId, pointInTime);

        PointInTimeSnapshot? result = await inner.GetStateAtAsync(entityType, entityId, pointInTime, ct);

        activity?.SetTag("epoch.result.found", result is not null);
        EpochActivitySource.RecordResult(activity, result is not null ? 1 : 0);

        return result;
    }

    public async Task<IReadOnlyList<TimelineEntry>> GetTimelineAsync(
        string entityType, string entityId, CancellationToken ct = default)
    {
        using Activity? activity = EpochActivitySource.StartTimelineQuery(entityType, entityId);

        IReadOnlyList<TimelineEntry> result = await inner.GetTimelineAsync(entityType, entityId, ct);

        EpochActivitySource.RecordResult(activity, result.Count);
        return result;
    }

    public async Task<StateDiff> DiffAsync(
        string entityType, string entityId, DateTime from, DateTime to, CancellationToken ct = default)
    {
        using Activity? activity = EpochActivitySource.StartDiffQuery(entityType, entityId, from, to);

        StateDiff result = await inner.DiffAsync(entityType, entityId, from, to, ct);

        EpochActivitySource.RecordResult(activity, result.Changes.Count);
        return result;
    }

    public async Task<CausalityNode?> BuildCausalityGraphAsync(
        string correlationId, CancellationToken ct = default)
    {
        using Activity? activity = EpochActivitySource.Source.StartActivity("epoch.query.causality");
        activity?.SetTag("epoch.correlation_id", correlationId);

        CausalityNode? result = await inner.BuildCausalityGraphAsync(correlationId, ct);

        EpochActivitySource.RecordResult(activity, result is not null ? 1 : 0);
        return result;
    }
}
