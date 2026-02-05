using System.Diagnostics;
using System.Text.Json;
using Epoch.Core;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Epoch.MediatR;

/// <summary>
/// MediatR pipeline behavior that captures command/query execution context.
/// Automatically correlates state changes triggered by a command/query
/// and captures timing, input, output, and failures.
/// </summary>
public sealed class EpochMediatRBehavior<TRequest, TResponse>(
    IEpochContext epochContext,
    IMediatRTraceStore traceStore,
    ILogger<EpochMediatRBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        string commandType = typeof(TRequest).Name;
        string traceId = Guid.NewGuid().ToString();

        // Propagate causation chain
        if (epochContext is HttpEpochContext httpCtx)
        {
            httpCtx.CausationId = traceId;
        }

        MediatRTrace trace = new()
        {
            Id = Guid.NewGuid(),
            TraceId = traceId,
            CommandType = commandType,
            CommandPayload = SerializeSafe(request),
            CorrelationId = epochContext.CorrelationId,
            UserId = epochContext.UserId,
            StartedAt = DateTime.UtcNow
        };

        Stopwatch sw = Stopwatch.StartNew();

        try
        {
            TResponse response = await next();
            sw.Stop();

            trace = trace with
            {
                Duration = sw.Elapsed,
                ResponsePayload = SerializeSafe(response),
                Succeeded = true,
                CompletedAt = DateTime.UtcNow
            };

            await traceStore.StoreAsync(trace, ct);

            logger.LogDebug("MediatR {CommandType} completed in {Duration}ms",
                commandType, sw.ElapsedMilliseconds);

            return response;
        }
        catch (Exception ex)
        {
            sw.Stop();

            trace = trace with
            {
                Duration = sw.Elapsed,
                Succeeded = false,
                ErrorMessage = ex.Message,
                ErrorType = ex.GetType().FullName,
                CompletedAt = DateTime.UtcNow
            };

            await traceStore.StoreAsync(trace, ct);

            logger.LogError(ex, "MediatR {CommandType} failed after {Duration}ms",
                commandType, sw.ElapsedMilliseconds);

            throw;
        }
    }

    private static string? SerializeSafe(object? obj)
    {
        if (obj is null) return null;
        try { return JsonSerializer.Serialize(obj); }
        catch { return obj.ToString(); }
    }
}

/// <summary>Captured MediatR command/query trace.</summary>
public sealed record MediatRTrace
{
    public required Guid Id { get; init; }
    public required string TraceId { get; init; }
    public required string CommandType { get; init; }
    public string? CommandPayload { get; init; }
    public string? ResponsePayload { get; init; }
    public string? CorrelationId { get; init; }
    public string? UserId { get; init; }
    public required DateTime StartedAt { get; init; }
    public DateTime? CompletedAt { get; init; }
    public TimeSpan? Duration { get; init; }
    public bool Succeeded { get; init; }
    public string? ErrorMessage { get; init; }
    public string? ErrorType { get; init; }
}

/// <summary>Store for MediatR command/query traces.</summary>
public interface IMediatRTraceStore
{
    Task StoreAsync(MediatRTrace trace, CancellationToken ct = default);
    Task<MediatRTrace?> GetByTraceIdAsync(string traceId, CancellationToken ct = default);
    Task<IReadOnlyList<MediatRTrace>> GetByCorrelationAsync(string correlationId, CancellationToken ct = default);
    Task<IReadOnlyList<MediatRTrace>> GetByCommandTypeAsync(string commandType, DateTime from, DateTime to, CancellationToken ct = default);
    Task<IReadOnlyList<MediatRTrace>> GetFailuresAsync(DateTime from, DateTime to, CancellationToken ct = default);
}

/// <summary>In-memory implementation for development/testing.</summary>
public sealed class InMemoryMediatRTraceStore : IMediatRTraceStore
{
    private readonly List<MediatRTrace> _traces = [];

    public Task StoreAsync(MediatRTrace trace, CancellationToken ct = default)
    {
        _traces.Add(trace);
        return Task.CompletedTask;
    }

    public Task<MediatRTrace?> GetByTraceIdAsync(string traceId, CancellationToken ct = default)
        => Task.FromResult(_traces.FirstOrDefault(t => t.TraceId == traceId));

    public Task<IReadOnlyList<MediatRTrace>> GetByCorrelationAsync(string correlationId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<MediatRTrace>>(
            _traces.Where(t => t.CorrelationId == correlationId).ToList());

    public Task<IReadOnlyList<MediatRTrace>> GetByCommandTypeAsync(
        string commandType, DateTime from, DateTime to, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<MediatRTrace>>(
            _traces.Where(t => t.CommandType == commandType
                            && t.StartedAt >= from && t.StartedAt <= to).ToList());

    public Task<IReadOnlyList<MediatRTrace>> GetFailuresAsync(
        DateTime from, DateTime to, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<MediatRTrace>>(
            _traces.Where(t => !t.Succeeded && t.StartedAt >= from && t.StartedAt <= to).ToList());
}
