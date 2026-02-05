using Epoch.AspNetCore;
using Epoch.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Epoch.Tests;

public class EpochTraceMiddlewareTests
{
    [Fact]
    public async Task InvokeAsync_CapturesRequestAndResponse()
    {
        InMemoryRequestTraceStore traceStore = new();
        EpochOptions options = new();
        HttpEpochContext epochCtx = new();

        ServiceCollection services = new();
        services.AddSingleton<IEpochContext>(epochCtx);
        ServiceProvider sp = services.BuildServiceProvider();

        DefaultHttpContext context = new();
        context.RequestServices = sp;
        context.Request.Method = "GET";
        context.Request.Path = "/api/test";
        context.Response.Body = new MemoryStream();

        RequestDelegate next = ctx =>
        {
            ctx.Response.StatusCode = 200;
            return ctx.Response.WriteAsync("Hello");
        };

        EpochTraceMiddleware middleware = new(
            next, traceStore, options, NullLogger<EpochTraceMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Assert.Single(traceStore.Traces);
        Assert.Equal("GET", traceStore.Traces[0].HttpMethod);
        Assert.Equal("/api/test", traceStore.Traces[0].Path);
        Assert.Equal(200, traceStore.Traces[0].StatusCode);
    }

    [Fact]
    public async Task InvokeAsync_SkipsExcludedPaths()
    {
        InMemoryRequestTraceStore traceStore = new();
        EpochOptions options = new();
        HttpEpochContext epochCtx = new();

        ServiceCollection services = new();
        services.AddSingleton<IEpochContext>(epochCtx);
        ServiceProvider sp = services.BuildServiceProvider();

        DefaultHttpContext context = new();
        context.RequestServices = sp;
        context.Request.Method = "GET";
        context.Request.Path = "/health";
        context.Response.Body = new MemoryStream();

        bool nextCalled = false;
        RequestDelegate next = _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        };

        EpochTraceMiddleware middleware = new(
            next, traceStore, options, NullLogger<EpochTraceMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Assert.True(nextCalled);
        Assert.Empty(traceStore.Traces);
    }

    [Fact]
    public async Task InvokeAsync_SkipsRequestBody_WhenDisabled()
    {
        InMemoryRequestTraceStore traceStore = new();
        EpochOptions options = new() { CaptureRequestBodies = false };
        HttpEpochContext epochCtx = new();

        ServiceCollection services = new();
        services.AddSingleton<IEpochContext>(epochCtx);
        ServiceProvider sp = services.BuildServiceProvider();

        DefaultHttpContext context = new();
        context.RequestServices = sp;
        context.Request.Method = "POST";
        context.Request.Path = "/api/data";
        context.Request.Body = new MemoryStream("some body"u8.ToArray());
        context.Request.ContentLength = 9;
        context.Response.Body = new MemoryStream();

        RequestDelegate next = ctx =>
        {
            ctx.Response.StatusCode = 201;
            return Task.CompletedTask;
        };

        EpochTraceMiddleware middleware = new(
            next, traceStore, options, NullLogger<EpochTraceMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Assert.Single(traceStore.Traces);
        Assert.Null(traceStore.Traces[0].RequestBody);
    }

    [Fact]
    public async Task InvokeAsync_SkipsResponseBody_WhenDisabled()
    {
        InMemoryRequestTraceStore traceStore = new();
        EpochOptions options = new() { CaptureResponseBodies = false };
        HttpEpochContext epochCtx = new();

        ServiceCollection services = new();
        services.AddSingleton<IEpochContext>(epochCtx);
        ServiceProvider sp = services.BuildServiceProvider();

        DefaultHttpContext context = new();
        context.RequestServices = sp;
        context.Request.Method = "GET";
        context.Request.Path = "/api/data";
        context.Response.Body = new MemoryStream();

        RequestDelegate next = ctx =>
        {
            ctx.Response.StatusCode = 200;
            return ctx.Response.WriteAsync("response");
        };

        EpochTraceMiddleware middleware = new(
            next, traceStore, options, NullLogger<EpochTraceMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Assert.Single(traceStore.Traces);
        Assert.Null(traceStore.Traces[0].ResponseBody);
    }

    [Fact]
    public async Task InvokeAsync_SetsCorrelationFromHeader()
    {
        InMemoryRequestTraceStore traceStore = new();
        EpochOptions options = new();
        HttpEpochContext epochCtx = new();

        ServiceCollection services = new();
        services.AddSingleton<IEpochContext>(epochCtx);
        ServiceProvider sp = services.BuildServiceProvider();

        DefaultHttpContext context = new();
        context.RequestServices = sp;
        context.Request.Method = "GET";
        context.Request.Path = "/api/test";
        context.Request.Headers["X-Correlation-Id"] = "my-corr-123";
        context.Response.Body = new MemoryStream();

        RequestDelegate next = ctx =>
        {
            ctx.Response.StatusCode = 200;
            return Task.CompletedTask;
        };

        EpochTraceMiddleware middleware = new(
            next, traceStore, options, NullLogger<EpochTraceMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Assert.Equal("my-corr-123", epochCtx.CorrelationId);
    }
}
