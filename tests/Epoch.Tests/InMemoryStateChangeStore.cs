using Epoch.Core;

namespace Epoch.Tests;

public sealed class InMemoryStateChangeStore : IStateChangeStore
{
    private readonly List<StateChangeEvent> _events = [];

    public IReadOnlyList<StateChangeEvent> Events => _events;

    public Task StoreAsync(IReadOnlyList<StateChangeEvent> events, CancellationToken ct = default)
    {
        _events.AddRange(events);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<StateChangeEvent>> GetByEntityAsync(
        string entityType, string entityId, CancellationToken ct = default)
    {
        IReadOnlyList<StateChangeEvent> result = _events
            .Where(e => e.EntityType == entityType && e.EntityId == entityId)
            .OrderByDescending(e => e.OccurredAt)
            .ToList();
        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<StateChangeEvent>> GetByCorrelationAsync(
        string correlationId, CancellationToken ct = default)
    {
        IReadOnlyList<StateChangeEvent> result = _events
            .Where(e => e.CorrelationId == correlationId)
            .OrderBy(e => e.OccurredAt)
            .ToList();
        return Task.FromResult(result);
    }
}
