namespace Epoch.Core;

public interface IRequestTraceStore
{
    Task StoreAsync(RequestTrace trace, CancellationToken ct = default);
    Task<RequestTrace?> GetByRequestIdAsync(string requestId, CancellationToken ct = default);
    Task<IReadOnlyList<RequestTrace>> GetByTimeRangeAsync(DateTime from, DateTime to, CancellationToken ct = default);
}
