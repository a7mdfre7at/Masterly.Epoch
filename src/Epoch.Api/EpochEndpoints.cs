using Epoch.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Epoch.Api;

public static class EpochEndpoints
{
    public static IEndpointRouteBuilder MapEpochApi(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/epoch");

        // ── Core time-travel endpoints ─────────────────────────────
        group.MapGet("/{entityType}/{entityId}/at", GetStateAt);
        group.MapGet("/{entityType}/{entityId}/timeline", GetTimeline);
        group.MapGet("/{entityType}/{entityId}/diff", GetDiff);
        group.MapGet("/causality/{correlationId}", GetCausalityGraph);
        group.MapGet("/traces", GetTraces);
        group.MapPost("/replay/{requestId}", ReplayRequest);
        group.MapPost("/replay/batch", ReplayBatch);

        // ── Deep JSON diff ─────────────────────────────────────────
        group.MapGet("/{entityType}/{entityId}/deep-diff", GetDeepDiff);

        // ── Anomaly detection ──────────────────────────────────────
        group.MapGet("/anomalies/{entityType}/{entityId}", GetAnomalies);

        // ── State machine inference ────────────────────────────────
        group.MapGet("/statemachine/{entityType}", GetStateMachine);
        group.MapGet("/statemachine/{entityType}/validate/{entityId}", ValidateStateMachine);
        group.MapGet("/statemachine/{entityType}/mermaid", GetStateMachineMermaid);
        group.MapGet("/statemachine/{entityType}/dot", GetStateMachineDot);

        // ── Environment snapshot ───────────────────────────────────
        group.MapPost("/environment/snapshot", GetEnvironmentSnapshot);
        group.MapPost("/environment/diff", GetEnvironmentDiff);

        // ── Export ─────────────────────────────────────────────────
        group.MapGet("/{entityType}/{entityId}/export/json", ExportJson);
        group.MapGet("/{entityType}/{entityId}/export/csv", ExportCsv);
        group.MapGet("/{entityType}/{entityId}/export/jsonl", ExportJsonLines);

        // ── Redaction preview ──────────────────────────────────────
        group.MapPost("/redaction/preview", PreviewRedaction);

        return endpoints;
    }

    // ── Core handlers ──────────────────────────────────────────────

    private static async Task<IResult> GetStateAt(
        string entityType, string entityId, DateTime timestamp,
        TimeTravelQueryEngine engine, CancellationToken ct)
    {
        PointInTimeSnapshot? snapshot = await engine.GetStateAtAsync(entityType, entityId, timestamp, ct);
        return snapshot is null ? Results.NotFound() : Results.Ok(snapshot);
    }

    private static async Task<IResult> GetTimeline(
        string entityType, string entityId,
        TimeTravelQueryEngine engine, CancellationToken ct)
    {
        IReadOnlyList<TimelineEntry> timeline = await engine.GetTimelineAsync(entityType, entityId, ct);
        return Results.Ok(timeline);
    }

    private static async Task<IResult> GetDiff(
        string entityType, string entityId, DateTime from, DateTime to,
        TimeTravelQueryEngine engine, CancellationToken ct)
    {
        StateDiff diff = await engine.DiffAsync(entityType, entityId, from, to, ct);
        return Results.Ok(diff);
    }

    private static async Task<IResult> GetCausalityGraph(
        string correlationId, TimeTravelQueryEngine engine, CancellationToken ct)
    {
        CausalityNode? graph = await engine.BuildCausalityGraphAsync(correlationId, ct);
        return graph is null ? Results.NotFound() : Results.Ok(graph);
    }

    private static async Task<IResult> GetTraces(
        DateTime from, DateTime to,
        IRequestTraceStore traceStore, CancellationToken ct)
    {
        IReadOnlyList<RequestTrace> traces = await traceStore.GetByTimeRangeAsync(from, to, ct);
        return Results.Ok(traces);
    }

    private static async Task<IResult> ReplayRequest(
        string requestId, ReplayRequestBody body,
        ReplayEngine engine, CancellationToken ct)
    {
        ReplayResult result = await engine.ReplayRequestAsync(requestId, body.TargetBaseUrl, ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> ReplayBatch(
        BatchReplayRequestBody body, ReplayEngine engine, CancellationToken ct)
    {
        BatchReplayResult result = await engine.ReplayTimeWindowAsync(
            body.From, body.To, body.TargetBaseUrl, body.SpeedMultiplier, ct);
        return Results.Ok(result);
    }

    // ── Deep diff handler ──────────────────────────────────────────

    private static async Task<IResult> GetDeepDiff(
        string entityType, string entityId, DateTime from, DateTime to,
        TimeTravelQueryEngine engine, CancellationToken ct)
    {
        PointInTimeSnapshot? fromSnap = await engine.GetStateAtAsync(entityType, entityId, from, ct);
        PointInTimeSnapshot? toSnap = await engine.GetStateAtAsync(entityType, entityId, to, ct);

        JsonDiffResult diff = JsonDiffEngine.ComputeDiff(fromSnap?.State, toSnap?.State);
        IReadOnlyList<JsonPatchOperation> patch = JsonDiffEngine.GeneratePatch(diff);

        return Results.Ok(new { Diff = diff, Patch = patch });
    }

    // ── Anomaly handlers ───────────────────────────────────────────

    private static async Task<IResult> GetAnomalies(
        string entityType, string entityId,
        AnomalyDetector detector, CancellationToken ct)
    {
        AnomalyReport report = await detector.AnalyzeEntityAsync(entityType, entityId, ct);
        return Results.Ok(report);
    }

    // ── State machine handlers ─────────────────────────────────────

    private static async Task<IResult> GetStateMachine(
        string entityType, string property,
        StateMachineInferenceEngine smEngine,
        IStateChangeStore store, CancellationToken ct)
    {
        // Get all unique entity IDs for this type
        // For the API, we accept entity IDs as a query parameter
        // In production, you'd have a more efficient way to list entities
        return Results.Ok(new { Message = "Use POST /statemachine/{entityType}/infer with entityIds in body" });
    }

    private static async Task<IResult> ValidateStateMachine(
        string entityType, string entityId, string property,
        StateMachineInferenceEngine smEngine, CancellationToken ct)
    {
        // For validation, we need a pre-inferred state machine
        // This endpoint expects the state machine to be passed or cached
        return Results.Ok(new { Message = "Validate endpoint — provide inferred state machine" });
    }

    private static async Task<IResult> GetStateMachineMermaid(
        string entityType, string property,
        StateMachineInferenceEngine smEngine,
        IStateChangeStore store, CancellationToken ct)
    {
        return Results.Ok(new { Message = "Use POST with entityIds for Mermaid diagram" });
    }

    private static async Task<IResult> GetStateMachineDot(
        string entityType, string property,
        StateMachineInferenceEngine smEngine, CancellationToken ct)
    {
        return Results.Ok(new { Message = "Use POST with entityIds for DOT graph" });
    }

    // ── Environment snapshot handlers ──────────────────────────────

    private static async Task<IResult> GetEnvironmentSnapshot(
        EnvironmentSnapshotRequest body,
        EnvironmentSnapshotEngine envEngine, CancellationToken ct)
    {
        List<EntityQuery> queries = body.Entities
            .Select(e => new EntityQuery(e.EntityType, e.EntityIds))
            .ToList();

        EnvironmentSnapshot snapshot = await envEngine.CaptureAtAsync(body.Timestamp, queries, ct);
        return Results.Ok(snapshot);
    }

    private static async Task<IResult> GetEnvironmentDiff(
        EnvironmentDiffRequest body,
        EnvironmentSnapshotEngine envEngine, CancellationToken ct)
    {
        List<EntityQuery> queries = body.Entities
            .Select(e => new EntityQuery(e.EntityType, e.EntityIds))
            .ToList();

        EnvironmentDiff diff = await envEngine.DiffEnvironmentsAsync(body.From, body.To, queries, ct);
        return Results.Ok(diff);
    }

    // ── Export handlers ────────────────────────────────────────────

    private static async Task<IResult> ExportJson(
        string entityType, string entityId,
        SnapshotExporter exporter, CancellationToken ct)
    {
        string json = await exporter.ExportEntityHistoryAsJsonAsync(entityType, entityId, ct: ct);
        return Results.Content(json, "application/json");
    }

    private static async Task<IResult> ExportCsv(
        string entityType, string entityId,
        SnapshotExporter exporter, CancellationToken ct)
    {
        string csv = await exporter.ExportEntityHistoryAsCsvAsync(entityType, entityId, ct);
        return Results.Content(csv, "text/csv");
    }

    private static async Task<IResult> ExportJsonLines(
        string entityType, string entityId,
        SnapshotExporter exporter, CancellationToken ct)
    {
        string jsonl = await exporter.ExportAsJsonLinesAsync(entityType, entityId, ct);
        return Results.Content(jsonl, "application/x-ndjson");
    }

    // ── Redaction preview handler ──────────────────────────────────

    private static IResult PreviewRedaction(
        RedactionPreviewRequest body, RedactionEngine redaction)
    {
        IReadOnlyList<RedactionPreview> preview = redaction.Preview(body.EntityType, body.JsonState);
        string redacted = redaction.Redact(body.EntityType, body.JsonState);
        return Results.Ok(new { Preview = preview, RedactedState = redacted });
    }
}

// ── Request models ─────────────────────────────────────────────────

public sealed record ReplayRequestBody(string TargetBaseUrl);

public sealed record BatchReplayRequestBody(
    DateTime From, DateTime To, string TargetBaseUrl, double SpeedMultiplier = 1.0);

public sealed record EnvironmentSnapshotRequest(
    DateTime Timestamp, IReadOnlyList<EntityQueryRequest> Entities);

public sealed record EnvironmentDiffRequest(
    DateTime From, DateTime To, IReadOnlyList<EntityQueryRequest> Entities);

public sealed record EntityQueryRequest(string EntityType, IReadOnlyList<string> EntityIds);

public sealed record RedactionPreviewRequest(string EntityType, string JsonState);

public sealed record StateMachineInferRequest(
    string Property, IReadOnlyList<string> EntityIds);
