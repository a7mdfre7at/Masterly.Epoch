using System.Net;
using Epoch.Core;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Epoch.Tests;

public class ReplayEngineTests
{
    private readonly InMemoryRequestTraceStore _traceStore = new();

    [Fact]
    public async Task ReplayRequest_ThrowsWhenTraceNotFound()
    {
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        ReplayEngine engine = new(_traceStore, factory, NullLogger<ReplayEngine>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => engine.ReplayRequestAsync("nonexistent", "http://localhost"));
    }

    [Fact]
    public async Task ReplayRequest_SendsRequestAndReturnsResult()
    {
        await _traceStore.StoreAsync(new RequestTrace
        {
            Id = Guid.NewGuid(), RequestId = "req-1",
            HttpMethod = "GET", Path = "/api/test",
            RequestBody = null, StatusCode = 200,
            ResponseBody = "OK", Duration = TimeSpan.FromMilliseconds(50),
            OccurredAt = DateTime.UtcNow, Headers = new Dictionary<string, string>()
        });

        FakeHttpMessageHandler handler = new(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("OK")
        });
        HttpClient httpClient = new(handler) { BaseAddress = new Uri("http://localhost") };

        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("epoch-replay").Returns(httpClient);

        ReplayEngine engine = new(_traceStore, factory, NullLogger<ReplayEngine>.Instance);

        ReplayResult result = await engine.ReplayRequestAsync("req-1", "http://localhost");

        Assert.Equal("req-1", result.OriginalRequestId);
        Assert.Equal(200, result.OriginalStatusCode);
        Assert.Equal(200, result.ReplayStatusCode);
        Assert.True(result.StatusCodeMatch);
        Assert.True(result.ResponseMatch);
    }

    [Fact]
    public async Task ReplayRequest_DetectsMismatch()
    {
        await _traceStore.StoreAsync(new RequestTrace
        {
            Id = Guid.NewGuid(), RequestId = "req-2",
            HttpMethod = "POST", Path = "/api/data",
            RequestBody = """{"key":"value"}""", StatusCode = 200,
            ResponseBody = """{"result":"old"}""",
            Duration = TimeSpan.FromMilliseconds(100),
            OccurredAt = DateTime.UtcNow, Headers = new Dictionary<string, string>()
        });

        FakeHttpMessageHandler handler = new(new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("""{"error":"something broke"}""")
        });
        HttpClient httpClient = new(handler);

        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("epoch-replay").Returns(httpClient);

        ReplayEngine engine = new(_traceStore, factory, NullLogger<ReplayEngine>.Instance);

        ReplayResult result = await engine.ReplayRequestAsync("req-2", "http://localhost");

        Assert.False(result.StatusCodeMatch);
        Assert.Equal(200, result.OriginalStatusCode);
        Assert.Equal(500, result.ReplayStatusCode);
        Assert.False(result.ResponseMatch);
    }

    [Fact]
    public async Task ReplayTimeWindow_ReplaysAllRequestsInOrder()
    {
        DateTime t1 = new(2025, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        DateTime t2 = t1.AddSeconds(1);

        await _traceStore.StoreAsync(new RequestTrace
        {
            Id = Guid.NewGuid(), RequestId = "batch-1",
            HttpMethod = "GET", Path = "/api/a", RequestBody = null,
            StatusCode = 200, ResponseBody = "A",
            Duration = TimeSpan.FromMilliseconds(10),
            OccurredAt = t1, Headers = []
        });

        await _traceStore.StoreAsync(new RequestTrace
        {
            Id = Guid.NewGuid(), RequestId = "batch-2",
            HttpMethod = "GET", Path = "/api/b", RequestBody = null,
            StatusCode = 200, ResponseBody = "B",
            Duration = TimeSpan.FromMilliseconds(10),
            OccurredAt = t2, Headers = []
        });

        FakeHttpMessageHandler handler = new(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("A")
        });
        HttpClient httpClient = new(handler);

        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("epoch-replay").Returns(httpClient);

        ReplayEngine engine = new(_traceStore, factory, NullLogger<ReplayEngine>.Instance);

        // Use very high speed multiplier to avoid delays in tests
        BatchReplayResult result = await engine.ReplayTimeWindowAsync(
            t1.AddMinutes(-1), t2.AddMinutes(1), "http://localhost",
            speedMultiplier: 1000.0);

        Assert.Equal(2, result.TotalRequests);
        Assert.Equal(2, result.Results.Count);
    }
}

internal sealed class FakeHttpMessageHandler(HttpResponseMessage response) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        return Task.FromResult(response);
    }
}
