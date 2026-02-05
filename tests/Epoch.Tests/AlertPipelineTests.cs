using Epoch.Core;

namespace Epoch.Tests;

public class AlertPipelineTests
{
    [Fact]
    public async Task EntityChangeTypeTrigger_FiresOnMatch()
    {
        List<AlertPayload> received = [];

        AlertPipeline pipeline = new();
        pipeline.AddChannel(new CallbackAlertChannel
        {
            Name = "test",
            Callback = payload => { received.Add(payload); return Task.CompletedTask; }
        });
        pipeline.AddTrigger(new EntityChangeTypeTrigger
        {
            Name = "OrderDeleted",
            Severity = AlertSeverity.Critical,
            EntityType = "Order",
            TargetChangeType = ChangeType.Deleted
        });

        StateChangeEvent deleteEvent = new()
        {
            Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
            ChangeType = ChangeType.Deleted, PreviousState = "{}",
            CurrentState = "{}", ChangedProperties = "[]",
            OccurredAt = DateTime.UtcNow
        };

        await pipeline.EvaluateAsync(deleteEvent);

        Assert.Single(received);
        Assert.Equal("OrderDeleted", received[0].TriggerName);
        Assert.Equal(AlertSeverity.Critical, received[0].Severity);
    }

    [Fact]
    public async Task PropertyValueTrigger_FiresOnPropertyMatch()
    {
        List<AlertPayload> received = [];

        AlertPipeline pipeline = new();
        pipeline.AddChannel(new CallbackAlertChannel
        {
            Name = "test",
            Callback = payload => { received.Add(payload); return Task.CompletedTask; }
        });
        pipeline.AddTrigger(new PropertyValueTrigger
        {
            Name = "OrderCancelled",
            Severity = AlertSeverity.Warning,
            PropertyName = "Status",
            TargetValue = "Cancelled"
        });

        await pipeline.EvaluateAsync(new StateChangeEvent
        {
            Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
            ChangeType = ChangeType.Updated, PreviousState = "{}",
            CurrentState = """{"Status":"Cancelled"}""",
            ChangedProperties = """["Status"]""", OccurredAt = DateTime.UtcNow
        });

        Assert.Single(received);
        Assert.Equal("OrderCancelled", received[0].TriggerName);
    }

    [Fact]
    public async Task MinSeverityFilter_SkipsLowSeverity()
    {
        List<AlertPayload> received = [];

        AlertPipeline pipeline = new();
        pipeline.AddChannel(new CallbackAlertChannel
        {
            Name = "critical-only",
            MinSeverity = AlertSeverity.Critical,
            Callback = payload => { received.Add(payload); return Task.CompletedTask; }
        });
        pipeline.AddTrigger(new EntityChangeTypeTrigger
        {
            Name = "OrderUpdated",
            Severity = AlertSeverity.Info,
            EntityType = "Order",
            TargetChangeType = ChangeType.Updated
        });

        await pipeline.EvaluateAsync(new StateChangeEvent
        {
            Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
            ChangeType = ChangeType.Updated, PreviousState = "{}",
            CurrentState = "{}", ChangedProperties = "[]",
            OccurredAt = DateTime.UtcNow
        });

        Assert.Empty(received);
    }

    [Fact]
    public async Task CustomPredicateTrigger_WorksWithLambda()
    {
        List<AlertPayload> received = [];

        AlertPipeline pipeline = new();
        pipeline.AddChannel(new CallbackAlertChannel
        {
            Name = "test",
            Callback = payload => { received.Add(payload); return Task.CompletedTask; }
        });
        pipeline.AddTrigger(new CustomPredicateTrigger
        {
            Name = "HighValueOrder",
            Severity = AlertSeverity.Warning,
            Predicate = e =>
            {
                try
                {
                    var doc = System.Text.Json.JsonDocument.Parse(e.CurrentState);
                    return doc.RootElement.TryGetProperty("Total", out var el)
                           && el.TryGetDouble(out double val) && val > 10000;
                }
                catch { return false; }
            },
            DescriptionBuilder = e => $"High value order: {e.EntityId}"
        });

        await pipeline.EvaluateAsync(new StateChangeEvent
        {
            Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
            ChangeType = ChangeType.Created, PreviousState = null,
            CurrentState = """{"Total":15000}""",
            ChangedProperties = "[]", OccurredAt = DateTime.UtcNow
        });

        Assert.Single(received);
    }

    [Fact]
    public async Task EvaluateAnomalies_BroadcastsAlerts()
    {
        List<AlertPayload> received = [];

        AlertPipeline pipeline = new();
        pipeline.AddChannel(new CallbackAlertChannel
        {
            Name = "test",
            Callback = payload => { received.Add(payload); return Task.CompletedTask; }
        });

        AnomalyReport report = new()
        {
            EntityType = "Order", EntityId = "1",
            TotalEvents = 5, AnalyzedAt = DateTime.UtcNow,
            Severity = AnomalySeverity.Critical,
            Anomalies =
            [
                new Anomaly
                {
                    RuleName = "ForbiddenTransition",
                    Severity = AnomalySeverity.Critical,
                    Description = "Bad transition",
                    EventId = Guid.NewGuid(),
                    OccurredAt = DateTime.UtcNow
                }
            ]
        };

        await pipeline.EvaluateAnomaliesAsync(report);

        Assert.Single(received);
        Assert.Contains("Anomaly:", received[0].TriggerName);
    }
}
