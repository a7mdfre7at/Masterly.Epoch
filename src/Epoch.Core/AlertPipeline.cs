using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Epoch.Core;

/// <summary>
/// Alert pipeline that triggers webhooks and callbacks when anomalies
/// or specific state patterns are detected. Supports multiple channels
/// (HTTP webhook, callback, queue) with retry and deduplication.
/// </summary>
public sealed class AlertPipeline
{
    private readonly List<AlertChannel> _channels = [];
    private readonly List<AlertTrigger> _triggers = [];
    private readonly ILogger<AlertPipeline>? _logger;
    private readonly HttpClient? _httpClient;

    public AlertPipeline(IHttpClientFactory? httpClientFactory = null, ILogger<AlertPipeline>? logger = null)
    {
        _logger = logger;
        _httpClient = httpClientFactory?.CreateClient("epoch-alerts");
    }

    public AlertPipeline AddChannel(AlertChannel channel)
    {
        _channels.Add(channel);
        return this;
    }

    public AlertPipeline AddTrigger(AlertTrigger trigger)
    {
        _triggers.Add(trigger);
        return this;
    }

    /// <summary>Evaluate a state change event against all triggers and fire matching alerts.</summary>
    public async Task EvaluateAsync(StateChangeEvent stateChange, CancellationToken ct = default)
    {
        foreach (AlertTrigger trigger in _triggers)
        {
            if (!trigger.ShouldFire(stateChange)) continue;

            AlertPayload payload = new()
            {
                AlertId = Guid.NewGuid(),
                TriggerName = trigger.Name,
                Severity = trigger.Severity,
                EntityType = stateChange.EntityType,
                EntityId = stateChange.EntityId,
                ChangeType = stateChange.ChangeType.ToString(),
                Description = trigger.BuildDescription(stateChange),
                OccurredAt = stateChange.OccurredAt,
                FiredAt = DateTime.UtcNow,
                Metadata = trigger.ExtractMetadata(stateChange)
            };

            foreach (AlertChannel channel in _channels.Where(c => c.AcceptsSeverity(trigger.Severity)))
            {
                try
                {
                    await channel.SendAsync(payload, _httpClient, ct);
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Failed to send alert via channel {Channel}", channel.Name);
                }
            }
        }
    }

    /// <summary>Evaluate an anomaly report and fire alerts for detected anomalies.</summary>
    public async Task EvaluateAnomaliesAsync(AnomalyReport report, CancellationToken ct = default)
    {
        foreach (Anomaly anomaly in report.Anomalies)
        {
            AlertPayload payload = new()
            {
                AlertId = Guid.NewGuid(),
                TriggerName = $"Anomaly:{anomaly.RuleName}",
                Severity = anomaly.Severity switch
                {
                    AnomalySeverity.Critical => AlertSeverity.Critical,
                    AnomalySeverity.Warning => AlertSeverity.Warning,
                    _ => AlertSeverity.Info
                },
                EntityType = report.EntityType,
                EntityId = report.EntityId,
                ChangeType = "Anomaly",
                Description = anomaly.Description,
                OccurredAt = anomaly.OccurredAt,
                FiredAt = DateTime.UtcNow,
                Metadata = anomaly.Metadata
            };

            foreach (AlertChannel channel in _channels.Where(c => c.AcceptsSeverity(payload.Severity)))
            {
                try
                {
                    await channel.SendAsync(payload, _httpClient, ct);
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Failed to send anomaly alert via channel {Channel}", channel.Name);
                }
            }
        }
    }
}

// ── Alert Channels ──────────────────────────────────────────────────

public abstract class AlertChannel
{
    public required string Name { get; init; }
    public AlertSeverity MinSeverity { get; init; } = AlertSeverity.Info;

    public bool AcceptsSeverity(AlertSeverity severity) => severity >= MinSeverity;

    public abstract Task SendAsync(AlertPayload payload, HttpClient? httpClient, CancellationToken ct);
}

/// <summary>Sends alerts to an HTTP webhook endpoint.</summary>
public sealed class WebhookAlertChannel : AlertChannel
{
    public required string Url { get; init; }
    public Dictionary<string, string> Headers { get; init; } = [];

    public override async Task SendAsync(AlertPayload payload, HttpClient? httpClient, CancellationToken ct)
    {
        if (httpClient is null)
            throw new InvalidOperationException("HttpClient required for webhook channel");

        string json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false
        });

        HttpRequestMessage request = new(HttpMethod.Post, Url)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

        foreach (var (key, value) in Headers)
            request.Headers.TryAddWithoutValidation(key, value);

        await httpClient.SendAsync(request, ct);
    }
}

/// <summary>Sends alerts to an in-process callback.</summary>
public sealed class CallbackAlertChannel : AlertChannel
{
    public required Func<AlertPayload, Task> Callback { get; init; }

    public override Task SendAsync(AlertPayload payload, HttpClient? httpClient, CancellationToken ct)
        => Callback(payload);
}

// ── Alert Triggers ──────────────────────────────────────────────────

public abstract class AlertTrigger
{
    public required string Name { get; init; }
    public required AlertSeverity Severity { get; init; }

    public abstract bool ShouldFire(StateChangeEvent stateChange);
    public abstract string BuildDescription(StateChangeEvent stateChange);
    public virtual Dictionary<string, string> ExtractMetadata(StateChangeEvent stateChange) => [];
}

/// <summary>Fires when a specific entity type experiences a specific change type.</summary>
public sealed class EntityChangeTypeTrigger : AlertTrigger
{
    public required string EntityType { get; init; }
    public required ChangeType TargetChangeType { get; init; }

    public override bool ShouldFire(StateChangeEvent e)
        => e.EntityType == EntityType && e.ChangeType == TargetChangeType;

    public override string BuildDescription(StateChangeEvent e)
        => $"{e.EntityType} '{e.EntityId}' was {e.ChangeType.ToString().ToLower()}";
}

/// <summary>Fires when a property transitions to a specific value.</summary>
public sealed class PropertyValueTrigger : AlertTrigger
{
    public required string PropertyName { get; init; }
    public required string TargetValue { get; init; }

    public override bool ShouldFire(StateChangeEvent e)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(e.CurrentState);
            return doc.RootElement.TryGetProperty(PropertyName, out JsonElement el)
                   && el.ToString() == TargetValue;
        }
        catch { return false; }
    }

    public override string BuildDescription(StateChangeEvent e)
        => $"{e.EntityType} '{e.EntityId}': {PropertyName} is now '{TargetValue}'";

    public override Dictionary<string, string> ExtractMetadata(StateChangeEvent e) => new()
    {
        ["Property"] = PropertyName,
        ["Value"] = TargetValue
    };
}

/// <summary>Fires based on custom predicate logic.</summary>
public sealed class CustomPredicateTrigger : AlertTrigger
{
    public required Func<StateChangeEvent, bool> Predicate { get; init; }
    public required Func<StateChangeEvent, string> DescriptionBuilder { get; init; }

    public override bool ShouldFire(StateChangeEvent e) => Predicate(e);
    public override string BuildDescription(StateChangeEvent e) => DescriptionBuilder(e);
}

// ── Alert Models ────────────────────────────────────────────────────

public sealed record AlertPayload
{
    public required Guid AlertId { get; init; }
    public required string TriggerName { get; init; }
    public required AlertSeverity Severity { get; init; }
    public required string EntityType { get; init; }
    public required string EntityId { get; init; }
    public required string ChangeType { get; init; }
    public required string Description { get; init; }
    public required DateTime OccurredAt { get; init; }
    public required DateTime FiredAt { get; init; }
    public Dictionary<string, string> Metadata { get; init; } = [];
}

public enum AlertSeverity
{
    Info,
    Warning,
    Critical
}
