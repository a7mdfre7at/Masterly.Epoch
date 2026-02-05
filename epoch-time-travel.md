# ⏱️ Epoch — Time-Travel Debugging & State Management

> Debug production issues by traveling back in time. Every state change captured, every moment replayable.

---

## 1. Complete System Design

### Problem
Production debugging is archaeology. State is lost, causality unclear. When a customer reports "my order was cancelled incorrectly," developers spend hours reconstructing what happened from scattered logs. No tool lets you see exact entity state at a point in time, replay the sequence, or trace the causal chain.

### Architecture
```
CAPTURE LAYER ──→ EVENT STORE ──→ QUERY ENGINE ──→ REPLAY ENGINE
(EF Interceptor,    (State        (Point-in-Time,    (Request Replay,
 HTTP Middleware,     Changes,      Timeline, Diff,    Batch Replay,
 MediatR Pipeline)   Traces)       Causality Graph)   Step-Through)
```

### Core Capabilities

| Capability | Description |
|------------|-------------|
| **Point-in-Time** | Reconstruct any entity's exact state at any timestamp |
| **Timeline** | Ordered list of every change with diffs |
| **State Diff** | Compare entity state between two timestamps |
| **Causality Graph** | Trace which event caused which downstream changes |
| **Request Replay** | Re-execute a captured HTTP request against current code |
| **Correlation** | Link all state changes triggered by a single request |

---

## 2. Core Implementation Code

### 2.1 Domain Models

```csharp
namespace Epoch.Core;

public sealed class StateChangeEvent
{
    public required Guid Id { get; init; }
    public required string EntityType { get; init; }
    public required string EntityId { get; init; }
    public required ChangeType ChangeType { get; init; }
    public required string? PreviousState { get; init; }
    public required string CurrentState { get; init; }
    public required string ChangedProperties { get; init; }
    public required DateTime OccurredAt { get; init; }
    public string? CorrelationId { get; init; }
    public string? CausationId { get; init; }
    public string? UserId { get; init; }
    public string? RequestId { get; init; }
}

public sealed class RequestTrace
{
    public required Guid Id { get; init; }
    public required string RequestId { get; init; }
    public required string HttpMethod { get; init; }
    public required string Path { get; init; }
    public required string? RequestBody { get; init; }
    public required int StatusCode { get; init; }
    public required string? ResponseBody { get; init; }
    public required TimeSpan Duration { get; init; }
    public required DateTime OccurredAt { get; init; }
    public string? UserId { get; init; }
    public required Dictionary<string, string> Headers { get; init; }
}

public sealed record PointInTimeSnapshot(string EntityType, string EntityId, DateTime Timestamp, string State);
public sealed record TimelineEntry(DateTime Timestamp, string ChangeType, string Description, string? Diff);
public sealed record StateDiff(string EntityType, string EntityId, DateTime From, DateTime To, IReadOnlyList<PropertyDiff> Changes);
public sealed record PropertyDiff(string Property, string OldValue, string NewValue);
public sealed record CausalityNode(Guid EventId, string EventType, DateTime Timestamp, IReadOnlyList<CausalityNode> Children);
public enum ChangeType { Created, Updated, Deleted }
```

### 2.2 Core Interfaces

```csharp
namespace Epoch.Core;

public interface IEpochContext
{
    string? CorrelationId { get; }
    string? CausationId { get; }
    string? UserId { get; }
    string? RequestId { get; }
}

public interface IStateChangeStore
{
    Task StoreAsync(IReadOnlyList<StateChangeEvent> events, CancellationToken ct = default);
    Task<IReadOnlyList<StateChangeEvent>> GetByEntityAsync(string entityType, string entityId, CancellationToken ct = default);
    Task<IReadOnlyList<StateChangeEvent>> GetByCorrelationAsync(string correlationId, CancellationToken ct = default);
}

public interface IRequestTraceStore
{
    Task StoreAsync(RequestTrace trace, CancellationToken ct = default);
    Task<RequestTrace?> GetByRequestIdAsync(string requestId, CancellationToken ct = default);
    Task<IReadOnlyList<RequestTrace>> GetByTimeRangeAsync(DateTime from, DateTime to, CancellationToken ct = default);
}

public sealed class HttpEpochContext : IEpochContext
{
    public string? CorrelationId { get; set; }
    public string? CausationId { get; set; }
    public string? UserId { get; set; }
    public string? RequestId { get; set; }
}
```

### 2.3 EF Core State Capture Interceptor

```csharp
namespace Epoch.EntityFramework;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

/// <summary>
/// Intercepts SaveChanges to capture before/after state for all tracked entities.
/// </summary>
public sealed class EpochSaveChangesInterceptor(
    IStateChangeStore store,
    IEpochContext epochContext) : SaveChangesInterceptor
{
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken ct = default)
    {
        if (eventData.Context is null) return result;

        List<StateChangeEvent> events = [];

        foreach (EntityEntry entry in eventData.Context.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            string entityType = entry.Entity.GetType().Name;
            string entityId = entry.Properties
                .FirstOrDefault(p => p.Metadata.IsPrimaryKey())?.CurrentValue?.ToString() ?? "";

            string? previousState = entry.State != EntityState.Added
                ? JsonSerializer.Serialize(entry.OriginalValues.Properties
                    .ToDictionary(p => p.Name, p => entry.OriginalValues[p]))
                : null;

            string currentState = entry.State != EntityState.Deleted
                ? JsonSerializer.Serialize(entry.CurrentValues.Properties
                    .ToDictionary(p => p.Name, p => entry.CurrentValues[p]))
                : "{}";

            List<string> changed = entry.State == EntityState.Modified
                ? entry.Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name).ToList()
                : [];

            events.Add(new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = entityType, EntityId = entityId,
                ChangeType = entry.State switch
                {
                    EntityState.Added => Core.ChangeType.Created,
                    EntityState.Modified => Core.ChangeType.Updated,
                    EntityState.Deleted => Core.ChangeType.Deleted,
                    _ => Core.ChangeType.Updated
                },
                PreviousState = previousState, CurrentState = currentState,
                ChangedProperties = JsonSerializer.Serialize(changed),
                OccurredAt = DateTime.UtcNow, CorrelationId = epochContext.CorrelationId,
                CausationId = epochContext.CausationId, UserId = epochContext.UserId,
                RequestId = epochContext.RequestId
            });
        }

        if (events.Count > 0) await store.StoreAsync(events, ct);
        return result;
    }
}
```

### 2.4 HTTP Trace Middleware

```csharp
namespace Epoch.AspNetCore;

/// <summary>Captures full HTTP request/response pairs for replay.</summary>
public sealed class EpochTraceMiddleware(
    RequestDelegate next,
    IRequestTraceStore traceStore,
    ILogger<EpochTraceMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        string requestId = context.TraceIdentifier;

        HttpEpochContext epochCtx = (HttpEpochContext)context.RequestServices
            .GetRequiredService<IEpochContext>();
        epochCtx.RequestId = requestId;
        epochCtx.CorrelationId = context.Request.Headers["X-Correlation-Id"]
            .FirstOrDefault() ?? Guid.NewGuid().ToString();
        epochCtx.UserId = context.User?.Identity?.Name;

        string? requestBody = null;
        if (context.Request.ContentLength > 0)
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

        Dictionary<string, string> headers = context.Request.Headers
            .ToDictionary(h => h.Key, h => string.Join(",", h.Value.AsEnumerable()));

        try
        {
            await traceStore.StoreAsync(new RequestTrace
            {
                Id = Guid.NewGuid(), RequestId = requestId,
                HttpMethod = context.Request.Method, Path = context.Request.Path + context.Request.QueryString,
                RequestBody = requestBody, StatusCode = context.Response.StatusCode,
                ResponseBody = responseBody.Length > 50_000 ? "[truncated]" : responseBody,
                Duration = sw.Elapsed, OccurredAt = DateTime.UtcNow,
                UserId = epochCtx.UserId, Headers = headers
            });
        }
        catch (Exception ex) { logger.LogError(ex, "Failed to store trace {RequestId}", requestId); }
    }
}
```

### 2.5 Time-Travel Query Engine

```csharp
namespace Epoch.Core;

/// <summary>Point-in-time queries, timelines, diffs, and causality graphs.</summary>
public sealed class TimeTravelQueryEngine(IStateChangeStore store)
{
    /// <summary>Reconstruct entity state at a specific point in time.</summary>
    public async Task<PointInTimeSnapshot?> GetStateAtAsync(
        string entityType, string entityId, DateTime pointInTime, CancellationToken ct = default)
    {
        IReadOnlyList<StateChangeEvent> events = await store.GetByEntityAsync(entityType, entityId, ct);

        StateChangeEvent? lastEvent = events
            .Where(e => e.OccurredAt <= pointInTime)
            .OrderByDescending(e => e.OccurredAt)
            .FirstOrDefault();

        if (lastEvent is null || lastEvent.ChangeType == ChangeType.Deleted) return null;
        return new PointInTimeSnapshot(entityType, entityId, pointInTime, lastEvent.CurrentState);
    }

    /// <summary>Get complete timeline of an entity's changes.</summary>
    public async Task<IReadOnlyList<TimelineEntry>> GetTimelineAsync(
        string entityType, string entityId, CancellationToken ct = default)
    {
        IReadOnlyList<StateChangeEvent> events = await store.GetByEntityAsync(entityType, entityId, ct);

        return events.OrderBy(e => e.OccurredAt).Select(e =>
        {
            List<string> changed = JsonSerializer.Deserialize<List<string>>(e.ChangedProperties) ?? [];
            string? diff = changed.Count > 0 ? $"Changed: {string.Join(", ", changed)}" : null;
            return new TimelineEntry(e.OccurredAt, e.ChangeType.ToString(),
                $"{e.EntityType} {e.EntityId} was {e.ChangeType.ToString().ToLower()}", diff);
        }).ToList();
    }

    /// <summary>Compare entity state between two timestamps.</summary>
    public async Task<StateDiff> DiffAsync(
        string entityType, string entityId, DateTime from, DateTime to, CancellationToken ct = default)
    {
        PointInTimeSnapshot? fromSnap = await GetStateAtAsync(entityType, entityId, from, ct);
        PointInTimeSnapshot? toSnap = await GetStateAtAsync(entityType, entityId, to, ct);

        Dictionary<string, object?> fromDict = fromSnap is not null
            ? JsonSerializer.Deserialize<Dictionary<string, object?>>(fromSnap.State) ?? [] : [];
        Dictionary<string, object?> toDict = toSnap is not null
            ? JsonSerializer.Deserialize<Dictionary<string, object?>>(toSnap.State) ?? [] : [];

        HashSet<string> allKeys = [.. fromDict.Keys, .. toDict.Keys];
        List<PropertyDiff> diffs = allKeys
            .Select(key =>
            {
                string fromVal = fromDict.TryGetValue(key, out object? fv) ? fv?.ToString() ?? "null" : "(absent)";
                string toVal = toDict.TryGetValue(key, out object? tv) ? tv?.ToString() ?? "null" : "(absent)";
                return fromVal != toVal ? new PropertyDiff(key, fromVal, toVal) : null;
            })
            .Where(d => d is not null).Cast<PropertyDiff>().ToList();

        return new StateDiff(entityType, entityId, from, to, diffs);
    }

    /// <summary>Build causality tree showing event chain.</summary>
    public async Task<CausalityNode?> BuildCausalityGraphAsync(string correlationId, CancellationToken ct = default)
    {
        IReadOnlyList<StateChangeEvent> events = await store.GetByCorrelationAsync(correlationId, ct);
        if (events.Count == 0) return null;
        StateChangeEvent root = events.OrderBy(e => e.OccurredAt).First();
        return BuildNode(root, events);
    }

    private static CausalityNode BuildNode(StateChangeEvent current, IReadOnlyList<StateChangeEvent> all)
    {
        List<CausalityNode> children = all
            .Where(e => e.CausationId == current.Id.ToString())
            .OrderBy(e => e.OccurredAt)
            .Select(child => BuildNode(child, all)).ToList();
        return new CausalityNode(current.Id, current.ChangeType.ToString(), current.OccurredAt, children);
    }
}
```

### 2.6 Request Replay Engine

```csharp
namespace Epoch.Core;

/// <summary>Replays captured HTTP requests for debugging.</summary>
public sealed class ReplayEngine(
    IRequestTraceStore traceStore,
    IHttpClientFactory httpClientFactory,
    ILogger<ReplayEngine> logger)
{
    /// <summary>Replay a single captured request.</summary>
    public async Task<ReplayResult> ReplayRequestAsync(
        string requestId, string targetBaseUrl, CancellationToken ct = default)
    {
        RequestTrace trace = await traceStore.GetByRequestIdAsync(requestId, ct)
            ?? throw new InvalidOperationException($"Request trace '{requestId}' not found");

        logger.LogInformation("Replaying {Method} {Path} (original: {Status})",
            trace.HttpMethod, trace.Path, trace.StatusCode);

        HttpClient client = httpClientFactory.CreateClient("epoch-replay");
        HttpRequestMessage request = new(new HttpMethod(trace.HttpMethod), $"{targetBaseUrl}{trace.Path}");

        if (trace.RequestBody is not null)
            request.Content = new StringContent(trace.RequestBody, Encoding.UTF8, "application/json");

        Stopwatch sw = Stopwatch.StartNew();
        HttpResponseMessage response = await client.SendAsync(request, ct);
        sw.Stop();

        string responseBody = await response.Content.ReadAsStringAsync(ct);
        return new ReplayResult
        {
            OriginalRequestId = requestId,
            OriginalStatusCode = trace.StatusCode, ReplayStatusCode = (int)response.StatusCode,
            OriginalDuration = trace.Duration, ReplayDuration = sw.Elapsed,
            StatusCodeMatch = trace.StatusCode == (int)response.StatusCode,
            ResponseMatch = responseBody == (trace.ResponseBody ?? ""),
            ReplayedAt = DateTime.UtcNow
        };
    }

    /// <summary>Replay all requests in a time window at configurable speed.</summary>
    public async Task<BatchReplayResult> ReplayTimeWindowAsync(
        DateTime from, DateTime to, string targetBaseUrl,
        double speedMultiplier = 1.0, CancellationToken ct = default)
    {
        IReadOnlyList<RequestTrace> traces = await traceStore.GetByTimeRangeAsync(from, to, ct);
        List<ReplayResult> results = [];
        RequestTrace? previous = null;

        foreach (RequestTrace trace in traces.OrderBy(t => t.OccurredAt))
        {
            if (previous is not null)
            {
                TimeSpan gap = trace.OccurredAt - previous.OccurredAt;
                TimeSpan adjusted = TimeSpan.FromMilliseconds(gap.TotalMilliseconds / speedMultiplier);
                if (adjusted.TotalMilliseconds > 0) await Task.Delay(adjusted, ct);
            }
            results.Add(await ReplayRequestAsync(trace.RequestId, targetBaseUrl, ct));
            previous = trace;
        }

        return new BatchReplayResult
        {
            TotalRequests = results.Count,
            StatusCodeMatches = results.Count(r => r.StatusCodeMatch),
            ResponseMatches = results.Count(r => r.ResponseMatch),
            Results = results
        };
    }
}

public sealed record ReplayResult
{
    public required string OriginalRequestId { get; init; }
    public required int OriginalStatusCode { get; init; }
    public required int ReplayStatusCode { get; init; }
    public required TimeSpan OriginalDuration { get; init; }
    public required TimeSpan ReplayDuration { get; init; }
    public required bool StatusCodeMatch { get; init; }
    public required bool ResponseMatch { get; init; }
    public required DateTime ReplayedAt { get; init; }
}

public sealed record BatchReplayResult
{
    public required int TotalRequests { get; init; }
    public required int StatusCodeMatches { get; init; }
    public required int ResponseMatches { get; init; }
    public required IReadOnlyList<ReplayResult> Results { get; init; }
}
```

### 2.7 Service Registration

```csharp
namespace Epoch.Core;

public static class EpochServiceExtensions
{
    public static IServiceCollection AddEpoch(this IServiceCollection services, Action<EpochOptions> configure)
    {
        EpochOptions options = new();
        configure(options);
        services.AddSingleton(options);
        services.AddScoped<HttpEpochContext>();
        services.AddScoped<IEpochContext>(sp => sp.GetRequiredService<HttpEpochContext>());
        services.AddScoped<TimeTravelQueryEngine>();
        services.AddScoped<ReplayEngine>();
        services.AddScoped<IStateChangeStore, PostgresStateChangeStore>();
        services.AddScoped<IRequestTraceStore, PostgresRequestTraceStore>();
        services.AddHttpClient("epoch-replay");
        return services;
    }

    public static IApplicationBuilder UseEpochTracing(this IApplicationBuilder app)
        => app.UseMiddleware<EpochTraceMiddleware>();

    public static DbContextOptionsBuilder AddEpochInterceptor(this DbContextOptionsBuilder options, IServiceProvider sp)
    {
        EpochSaveChangesInterceptor interceptor = new(
            sp.GetRequiredService<IStateChangeStore>(), sp.GetRequiredService<IEpochContext>());
        options.AddInterceptors(interceptor);
        return options;
    }
}

public sealed class EpochOptions
{
    public int RetentionDays { get; set; } = 90;
    public bool CaptureRequestBodies { get; set; } = true;
    public bool CaptureResponseBodies { get; set; } = true;
    public int MaxResponseBodySize { get; set; } = 50_000;
    public List<string> ExcludedPaths { get; } = ["/health", "/metrics"];
}
```

---

## 3. Database Schemas & API Contracts

### 3.1 Database Schema (PostgreSQL)

```sql
CREATE TABLE state_change_events (
    id                  UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    entity_type         VARCHAR(200) NOT NULL,
    entity_id           VARCHAR(200) NOT NULL,
    change_type         VARCHAR(20) NOT NULL,
    previous_state      JSONB,
    current_state       JSONB NOT NULL,
    changed_properties  JSONB DEFAULT '[]',
    occurred_at         TIMESTAMPTZ NOT NULL,
    correlation_id      VARCHAR(200),
    causation_id        VARCHAR(200),
    user_id             VARCHAR(200),
    request_id          VARCHAR(200)
);
CREATE INDEX idx_state_entity ON state_change_events(entity_type, entity_id, occurred_at DESC);
CREATE INDEX idx_state_correlation ON state_change_events(correlation_id);
CREATE INDEX idx_state_request ON state_change_events(request_id);

CREATE TABLE request_traces (
    id              UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    request_id      VARCHAR(200) NOT NULL UNIQUE,
    http_method     VARCHAR(10) NOT NULL,
    path            VARCHAR(2000) NOT NULL,
    request_body    TEXT,
    status_code     INT NOT NULL,
    response_body   TEXT,
    duration_ms     INT NOT NULL,
    user_id         VARCHAR(200),
    headers         JSONB DEFAULT '{}',
    occurred_at     TIMESTAMPTZ NOT NULL
);
CREATE INDEX idx_traces_occurred ON request_traces(occurred_at DESC);
CREATE INDEX idx_traces_path ON request_traces(path, occurred_at DESC);

-- Retention cleanup
CREATE OR REPLACE FUNCTION epoch_cleanup(retention_days INT DEFAULT 90)
RETURNS VOID AS $$
BEGIN
    DELETE FROM state_change_events WHERE occurred_at < NOW() - (retention_days || ' days')::INTERVAL;
    DELETE FROM request_traces WHERE occurred_at < NOW() - (retention_days || ' days')::INTERVAL;
END; $$ LANGUAGE plpgsql;
```

### 3.2 API Contracts

| Method | Endpoint | Description |
|--------|----------|-------------|
| GET | `/api/v1/epoch/{entityType}/{entityId}/at?timestamp=` | Point-in-time state |
| GET | `/api/v1/epoch/{entityType}/{entityId}/timeline` | Change timeline |
| GET | `/api/v1/epoch/{entityType}/{entityId}/diff?from=&to=` | State diff |
| GET | `/api/v1/epoch/causality/{correlationId}` | Causality tree |
| GET | `/api/v1/epoch/traces?from=&to=` | List traces |
| POST | `/api/v1/epoch/replay/{requestId}` | Replay request |
| POST | `/api/v1/epoch/replay/batch` | Replay time window |

---

## 4. Development Roadmap

| Phase | Weeks | Deliverable |
|-------|-------|-------------|
| **1 — Capture** | 1-6 | EF interceptor, HTTP middleware, PostgreSQL store |
| **2 — Query** | 7-12 | Point-in-time, timeline, diff, correlation |
| **3 — Causality** | 13-16 | Causality graph builder |
| **4 — Replay** | 17-22 | Single + batch replay, speed control |
| **5 — CLI & UI** | 23-28 | CLI commands, Blazor timeline visualizer |
| **6 — Launch** | 29-32 | NuGet, docs, samples |

*Version: 1.0.0-design*
