using Epoch.Core;

namespace Epoch.Tests;

public class AnomalyDetectorTests
{
    [Fact]
    public async Task ForbiddenTransition_DetectsViolation()
    {
        InMemoryStateChangeStore store = new();
        DateTime t1 = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await store.StoreAsync([
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = """{"Status":"Shipped"}""",
                ChangedProperties = "[]", OccurredAt = t1
            },
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
                ChangeType = ChangeType.Updated,
                PreviousState = """{"Status":"Shipped"}""",
                CurrentState = """{"Status":"Pending"}""",
                ChangedProperties = """["Status"]""",
                OccurredAt = t1.AddMinutes(5)
            }
        ]);

        AnomalyDetector detector = new(store);
        detector.AddRule(new ForbiddenTransitionRule("Status", [("Shipped", "Pending")]));

        AnomalyReport report = await detector.AnalyzeEntityAsync("Order", "1");

        Assert.True(report.Anomalies.Count > 0);
        Assert.Contains(report.Anomalies, a => a.RuleName == "ForbiddenTransition");
        Assert.Equal(AnomalySeverity.Critical, report.Severity);
    }

    [Fact]
    public async Task RapidChange_DetectsSpike()
    {
        InMemoryStateChangeStore store = new();
        DateTime t1 = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        List<StateChangeEvent> events = [];
        for (int i = 0; i < 10; i++)
        {
            events.Add(new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "User", EntityId = "1",
                ChangeType = ChangeType.Updated,
                PreviousState = "{}", CurrentState = $"{{\"v\":{i}}}",
                ChangedProperties = """["v"]""",
                OccurredAt = t1.AddSeconds(i)
            });
        }
        await store.StoreAsync(events);

        AnomalyDetector detector = new(store);
        detector.AddRule(new RapidChangeRule(TimeSpan.FromSeconds(15), 5));

        AnomalyReport report = await detector.AnalyzeEntityAsync("User", "1");

        Assert.True(report.Anomalies.Count > 0);
        Assert.Contains(report.Anomalies, a => a.RuleName == "RapidChange");
    }

    [Fact]
    public async Task ValueBounds_DetectsOutOfRange()
    {
        InMemoryStateChangeStore store = new();
        DateTime t1 = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await store.StoreAsync([new StateChangeEvent
        {
            Id = Guid.NewGuid(), EntityType = "Product", EntityId = "1",
            ChangeType = ChangeType.Updated, PreviousState = "{}",
            CurrentState = """{"Price":-5.0}""",
            ChangedProperties = """["Price"]""", OccurredAt = t1
        }]);

        AnomalyDetector detector = new(store);
        detector.AddRule(new ValueBoundsRule("Price", min: 0));

        AnomalyReport report = await detector.AnalyzeEntityAsync("Product", "1");

        Assert.Single(report.Anomalies);
        Assert.Equal("ValueOutOfBounds", report.Anomalies[0].RuleName);
    }

    [Fact]
    public async Task OffHoursChange_DetectsAfterHours()
    {
        InMemoryStateChangeStore store = new();
        // 3 AM UTC
        DateTime t1 = new(2025, 1, 1, 3, 0, 0, DateTimeKind.Utc);

        await store.StoreAsync([new StateChangeEvent
        {
            Id = Guid.NewGuid(), EntityType = "Config", EntityId = "1",
            ChangeType = ChangeType.Updated, PreviousState = "{}",
            CurrentState = """{"Setting":"changed"}""",
            ChangedProperties = "[]", OccurredAt = t1
        }]);

        AnomalyDetector detector = new(store);
        detector.AddRule(new OffHoursChangeRule(
            new TimeOnly(9, 0), new TimeOnly(17, 0)));

        AnomalyReport report = await detector.AnalyzeEntityAsync("Config", "1");

        Assert.Single(report.Anomalies);
        Assert.Equal("OffHoursChange", report.Anomalies[0].RuleName);
    }

    [Fact]
    public async Task PhantomDelete_DetectsUnexpectedDeletion()
    {
        InMemoryStateChangeStore store = new();
        DateTime t1 = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await store.StoreAsync([
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = """{"Status":"Processing"}""",
                ChangedProperties = "[]", OccurredAt = t1
            },
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
                ChangeType = ChangeType.Deleted,
                PreviousState = """{"Status":"Processing"}""",
                CurrentState = "{}",
                ChangedProperties = "[]", OccurredAt = t1.AddMinutes(5)
            }
        ]);

        AnomalyDetector detector = new(store);
        detector.AddRule(new PhantomDeleteRule("Status", ["Cancelled", "Completed"]));

        AnomalyReport report = await detector.AnalyzeEntityAsync("Order", "1");

        Assert.Contains(report.Anomalies, a => a.RuleName == "PhantomDelete");
    }

    [Fact]
    public async Task NoAnomalies_ReturnsCleanReport()
    {
        InMemoryStateChangeStore store = new();
        DateTime t1 = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await store.StoreAsync([new StateChangeEvent
        {
            Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
            ChangeType = ChangeType.Created, PreviousState = null,
            CurrentState = """{"Status":"Pending","Price":10}""",
            ChangedProperties = "[]", OccurredAt = t1
        }]);

        AnomalyDetector detector = new(store);
        detector.AddRule(new ValueBoundsRule("Price", min: 0, max: 1000));

        AnomalyReport report = await detector.AnalyzeEntityAsync("Order", "1");

        Assert.Empty(report.Anomalies);
        Assert.Equal(AnomalySeverity.None, report.Severity);
    }
}
