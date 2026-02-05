using System.Diagnostics;
using Epoch.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epoch.AspNetCore;

/// <summary>
/// Captures full HTTP request/response pairs for replay.
/// </summary>
public sealed class EpochTraceMiddleware(
    RequestDelegate next,
    IRequestTraceStore traceStore,
    EpochOptions options,
    ILogger<EpochTraceMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        string path = context.Request.Path.Value ?? "";
        if (options.ExcludedPaths.Any(excluded =>
                path.StartsWith(excluded, StringComparison.OrdinalIgnoreCase)))
        {
            await next(context);
            return;
        }

        string requestId = context.TraceIdentifier;

        HttpEpochContext epochCtx = (HttpEpochContext)context.RequestServices
            .GetRequiredService<IEpochContext>();
        epochCtx.RequestId = requestId;
        epochCtx.CorrelationId = context.Request.Headers["X-Correlation-Id"]
            .FirstOrDefault() ?? Guid.NewGuid().ToString();
        epochCtx.UserId = context.User?.Identity?.Name;

        string? requestBody = null;
        if (options.CaptureRequestBodies && context.Request.ContentLength > 0)
        {
            context.Request.EnableBuffering();
            using StreamReader reader = new(context.Request.Body, leaveOpen: true);
            requestBody = await reader.ReadToEndAsync();
            context.Request.Body.Position = 0;
        }

        Stream originalBody = context.Response.Body;
        using MemoryStream responseBuffer = new();
        context.Response.Body = responseBuffer;

        Stopwatch sw = Stopwatch.StartNew();
        await next(context);
        sw.Stop();

        responseBuffer.Position = 0;
        string responseBody = await new StreamReader(responseBuffer).ReadToEndAsync();
        responseBuffer.Position = 0;
        await responseBuffer.CopyToAsync(originalBody);

        string? storedResponseBody = null;
        if (options.CaptureResponseBodies)
        {
            storedResponseBody = responseBody.Length > options.MaxResponseBodySize
                ? "[truncated]"
                : responseBody;
        }

        Dictionary<string, string> headers = context.Request.Headers
            .ToDictionary(h => h.Key, h => string.Join(",", h.Value.AsEnumerable()));

        try
        {
            await traceStore.StoreAsync(new RequestTrace
            {
                Id = Guid.NewGuid(),
                RequestId = requestId,
                HttpMethod = context.Request.Method,
                Path = context.Request.Path + context.Request.QueryString,
                RequestBody = requestBody,
                StatusCode = context.Response.StatusCode,
                ResponseBody = storedResponseBody,
                Duration = sw.Elapsed,
                OccurredAt = DateTime.UtcNow,
                UserId = epochCtx.UserId,
                Headers = headers
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to store trace {RequestId}", requestId);
        }
    }
}
