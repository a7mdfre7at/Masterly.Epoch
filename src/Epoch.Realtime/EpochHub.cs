using Epoch.Core;
using Microsoft.AspNetCore.SignalR;

namespace Epoch.Realtime;

/// <summary>
/// SignalR hub for real-time state change streaming.
/// Clients can subscribe to specific entity types, entities, or correlations
/// and receive live state change events as they happen.
/// </summary>
public sealed class EpochHub : Hub
{
    /// <summary>Subscribe to all state changes for a specific entity type.</summary>
    public async Task SubscribeToEntityType(string entityType)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"type:{entityType}");
        await Clients.Caller.SendAsync("Subscribed", new { Type = "EntityType", Value = entityType });
    }

    /// <summary>Subscribe to a specific entity's changes.</summary>
    public async Task SubscribeToEntity(string entityType, string entityId)
    {
        string group = $"entity:{entityType}:{entityId}";
        await Groups.AddToGroupAsync(Context.ConnectionId, group);
        await Clients.Caller.SendAsync("Subscribed", new { Type = "Entity", EntityType = entityType, EntityId = entityId });
    }

    /// <summary>Subscribe to a correlation chain.</summary>
    public async Task SubscribeToCorrelation(string correlationId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"corr:{correlationId}");
        await Clients.Caller.SendAsync("Subscribed", new { Type = "Correlation", CorrelationId = correlationId });
    }

    /// <summary>Subscribe to all state changes (firehose).</summary>
    public async Task SubscribeToAll()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, "all");
        await Clients.Caller.SendAsync("Subscribed", new { Type = "All" });
    }

    /// <summary>Unsubscribe from a group.</summary>
    public async Task Unsubscribe(string group)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, group);
        await Clients.Caller.SendAsync("Unsubscribed", new { Group = group });
    }
}
