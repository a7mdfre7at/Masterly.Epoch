using Epoch.Core;
using Microsoft.AspNetCore.SignalR;

namespace Epoch.Realtime;

/// <summary>
/// Broadcasts state changes to connected SignalR clients based on their subscriptions.
/// Integrate this into the state change pipeline to enable live streaming.
/// </summary>
public sealed class EpochRealtimeBroadcaster(IHubContext<EpochHub> hubContext)
{
    /// <summary>Broadcast a state change event to all relevant subscriber groups.</summary>
    public async Task BroadcastStateChangeAsync(StateChangeEvent stateChange, CancellationToken ct = default)
    {
        RealtimeStateChangeMessage message = new()
        {
            EventId = stateChange.Id,
            EntityType = stateChange.EntityType,
            EntityId = stateChange.EntityId,
            ChangeType = stateChange.ChangeType.ToString(),
            CurrentState = stateChange.CurrentState,
            ChangedProperties = stateChange.ChangedProperties,
            OccurredAt = stateChange.OccurredAt,
            CorrelationId = stateChange.CorrelationId,
            UserId = stateChange.UserId
        };

        List<Task> tasks =
        [
            // Firehose
            hubContext.Clients.Group("all")
                .SendAsync("StateChanged", message, ct),

            // Entity type subscribers
            hubContext.Clients.Group($"type:{stateChange.EntityType}")
                .SendAsync("StateChanged", message, ct),

            // Specific entity subscribers
            hubContext.Clients.Group($"entity:{stateChange.EntityType}:{stateChange.EntityId}")
                .SendAsync("StateChanged", message, ct)
        ];

        // Correlation subscribers
        if (stateChange.CorrelationId is not null)
        {
            tasks.Add(hubContext.Clients.Group($"corr:{stateChange.CorrelationId}")
                .SendAsync("StateChanged", message, ct));
        }

        await Task.WhenAll(tasks);
    }

    /// <summary>Broadcast an anomaly alert to all connected clients.</summary>
    public async Task BroadcastAnomalyAsync(AnomalyReport report, CancellationToken ct = default)
    {
        await hubContext.Clients.Group("all")
            .SendAsync("AnomalyDetected", report, ct);

        await hubContext.Clients.Group($"type:{report.EntityType}")
            .SendAsync("AnomalyDetected", report, ct);
    }
}

public sealed record RealtimeStateChangeMessage
{
    public required Guid EventId { get; init; }
    public required string EntityType { get; init; }
    public required string EntityId { get; init; }
    public required string ChangeType { get; init; }
    public required string CurrentState { get; init; }
    public required string ChangedProperties { get; init; }
    public required DateTime OccurredAt { get; init; }
    public string? CorrelationId { get; init; }
    public string? UserId { get; init; }
}
