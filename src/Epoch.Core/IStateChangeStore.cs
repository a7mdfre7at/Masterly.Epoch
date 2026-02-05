namespace Epoch.Core;

public interface IStateChangeStore
{
    Task StoreAsync(IReadOnlyList<StateChangeEvent> events, CancellationToken ct = default);
    Task<IReadOnlyList<StateChangeEvent>> GetByEntityAsync(string entityType, string entityId, CancellationToken ct = default);
    Task<IReadOnlyList<StateChangeEvent>> GetByCorrelationAsync(string correlationId, CancellationToken ct = default);
}
