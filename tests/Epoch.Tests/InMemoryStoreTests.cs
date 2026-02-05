using Epoch.Core;

namespace Epoch.Tests;

public class InMemoryStoreTests
{
    [Fact]
    public async Task StateChangeStore_StoresAndRetrievesByEntity()
    {
        InMemoryStateChangeStore store = new();

        StateChangeEvent evt = new()
        {
            Id = Guid.NewGuid(), EntityType = "User", EntityId = "1",
            ChangeType = ChangeType.Created, PreviousState = null,
            CurrentState = """{"Name":"Test"}""", ChangedProperties = "[]",
            OccurredAt = DateTime.UtcNow
        };

        await store.StoreAsync([evt]);

        IReadOnlyList<StateChangeEvent> result = await store.GetByEntityAsync("User", "1");
        Assert.Single(result);
        Assert.Equal(evt.Id, result[0].Id);
    }

    [Fact]
    public async Task StateChangeStore_RetrievesByCorrelation()
    {
        InMemoryStateChangeStore store = new();

        StateChangeEvent evt1 = new()
        {
            Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
            ChangeType = ChangeType.Created, PreviousState = null,
            CurrentState = "{}", ChangedProperties = "[]",
            OccurredAt = DateTime.UtcNow, CorrelationId = "corr-1"
        };

        StateChangeEvent evt2 = new()
        {
            Id = Guid.NewGuid(), EntityType = "Payment", EntityId = "1",
            ChangeType = ChangeType.Created, PreviousState = null,
            CurrentState = "{}", ChangedProperties = "[]",
            OccurredAt = DateTime.UtcNow.AddSeconds(1), CorrelationId = "corr-1"
        };

        StateChangeEvent evt3 = new()
        {
            Id = Guid.NewGuid(), EntityType = "Log", EntityId = "1",
            ChangeType = ChangeType.Created, PreviousState = null,
            CurrentState = "{}", ChangedProperties = "[]",
            OccurredAt = DateTime.UtcNow, CorrelationId = "corr-2"
        };

        await store.StoreAsync([evt1, evt2, evt3]);

        IReadOnlyList<StateChangeEvent> result = await store.GetByCorrelationAsync("corr-1");
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public async Task RequestTraceStore_StoresAndRetrievesByRequestId()
    {
        InMemoryRequestTraceStore store = new();

        RequestTrace trace = new()
        {
            Id = Guid.NewGuid(), RequestId = "req-1",
            HttpMethod = "GET", Path = "/api/test",
            RequestBody = null, StatusCode = 200,
            ResponseBody = "OK", Duration = TimeSpan.FromMilliseconds(50),
            OccurredAt = DateTime.UtcNow, Headers = []
        };

        await store.StoreAsync(trace);

        RequestTrace? result = await store.GetByRequestIdAsync("req-1");
        Assert.NotNull(result);
        Assert.Equal("req-1", result.RequestId);
    }

    [Fact]
    public async Task RequestTraceStore_ReturnsNull_WhenNotFound()
    {
        InMemoryRequestTraceStore store = new();

        RequestTrace? result = await store.GetByRequestIdAsync("nonexistent");
        Assert.Null(result);
    }

    [Fact]
    public async Task RequestTraceStore_FiltersByTimeRange()
    {
        InMemoryRequestTraceStore store = new();
        DateTime baseTime = new(2025, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        await store.StoreAsync(new RequestTrace
        {
            Id = Guid.NewGuid(), RequestId = "r1",
            HttpMethod = "GET", Path = "/a", RequestBody = null,
            StatusCode = 200, ResponseBody = null,
            Duration = TimeSpan.Zero, OccurredAt = baseTime,
            Headers = []
        });

        await store.StoreAsync(new RequestTrace
        {
            Id = Guid.NewGuid(), RequestId = "r2",
            HttpMethod = "GET", Path = "/b", RequestBody = null,
            StatusCode = 200, ResponseBody = null,
            Duration = TimeSpan.Zero, OccurredAt = baseTime.AddHours(2),
            Headers = []
        });

        await store.StoreAsync(new RequestTrace
        {
            Id = Guid.NewGuid(), RequestId = "r3",
            HttpMethod = "GET", Path = "/c", RequestBody = null,
            StatusCode = 200, ResponseBody = null,
            Duration = TimeSpan.Zero, OccurredAt = baseTime.AddHours(5),
            Headers = []
        });

        IReadOnlyList<RequestTrace> result = await store.GetByTimeRangeAsync(
            baseTime, baseTime.AddHours(3));

        Assert.Equal(2, result.Count);
    }
}
