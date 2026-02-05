using Epoch.Core;

namespace Epoch.Tests;

public sealed class InMemoryRequestTraceStore : IRequestTraceStore
{
    private readonly List<RequestTrace> _traces = [];

    public IReadOnlyList<RequestTrace> Traces => _traces;

    public Task StoreAsync(RequestTrace trace, CancellationToken ct = default)
    {
        _traces.Add(trace);
        return Task.CompletedTask;
    }

    public Task<RequestTrace?> GetByRequestIdAsync(string requestId, CancellationToken ct = default)
    {
        RequestTrace? result = _traces.FirstOrDefault(t => t.RequestId == requestId);
        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<RequestTrace>> GetByTimeRangeAsync(
        DateTime from, DateTime to, CancellationToken ct = default)
    {
        IReadOnlyList<RequestTrace> result = _traces
            .Where(t => t.OccurredAt >= from && t.OccurredAt <= to)
            .OrderBy(t => t.OccurredAt)
            .ToList();
        return Task.FromResult(result);
    }
}
