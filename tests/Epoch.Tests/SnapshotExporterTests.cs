using Epoch.Core;

namespace Epoch.Tests;

public class SnapshotExporterTests
{
    [Fact]
    public async Task ExportJson_ProducesValidJson()
    {
        InMemoryStateChangeStore store = new();
        TimeTravelQueryEngine queryEngine = new(store);
        SnapshotExporter exporter = new(store, queryEngine);
        DateTime t = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await store.StoreAsync([new StateChangeEvent
        {
            Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
            ChangeType = ChangeType.Created, PreviousState = null,
            CurrentState = """{"Status":"Pending"}""",
            ChangedProperties = "[]", OccurredAt = t
        }]);

        string json = await exporter.ExportEntityHistoryAsJsonAsync("Order", "1");

        Assert.Contains("Order", json);
        Assert.Contains("Pending", json);
        Assert.Contains("entityType", json); // camelCase
    }

    [Fact]
    public async Task ExportCsv_ProducesValidCsv()
    {
        InMemoryStateChangeStore store = new();
        TimeTravelQueryEngine queryEngine = new(store);
        SnapshotExporter exporter = new(store, queryEngine);
        DateTime t = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await store.StoreAsync([new StateChangeEvent
        {
            Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
            ChangeType = ChangeType.Created, PreviousState = null,
            CurrentState = """{"Status":"Pending"}""",
            ChangedProperties = "[]", OccurredAt = t
        }]);

        string csv = await exporter.ExportEntityHistoryAsCsvAsync("Order", "1");

        Assert.Contains("Id,EntityType,EntityId", csv);
        Assert.Contains("Order", csv);
        Assert.Contains("Created", csv);
    }

    [Fact]
    public async Task ExportJsonLines_OnePerLine()
    {
        InMemoryStateChangeStore store = new();
        TimeTravelQueryEngine queryEngine = new(store);
        SnapshotExporter exporter = new(store, queryEngine);
        DateTime t = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await store.StoreAsync([
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = """{"Status":"Pending"}""",
                ChangedProperties = "[]", OccurredAt = t
            },
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "Order", EntityId = "1",
                ChangeType = ChangeType.Updated,
                PreviousState = """{"Status":"Pending"}""",
                CurrentState = """{"Status":"Shipped"}""",
                ChangedProperties = """["Status"]""", OccurredAt = t.AddMinutes(10)
            }
        ]);

        string jsonl = await exporter.ExportAsJsonLinesAsync("Order", "1");

        string[] lines = jsonl.Trim().Split('\n');
        Assert.Equal(2, lines.Length);
    }

    [Fact]
    public void ExportEnvironmentDiffAsMarkdown_ProducesReport()
    {
        EnvironmentDiff diff = new()
        {
            From = new DateTime(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc),
            To = new DateTime(2025, 1, 1, 13, 0, 0, DateTimeKind.Utc),
            Created = 1, Modified = 1, Deleted = 0,
            Deltas =
            [
                new EntityStateDelta
                {
                    EntityType = "Order", EntityId = "1",
                    DeltaType = EntityDeltaType.Modified,
                    FromState = """{"Status":"Pending"}""",
                    ToState = """{"Status":"Shipped"}""",
                    Diff = JsonDiffEngine.ComputeDiff("""{"Status":"Pending"}""", """{"Status":"Shipped"}""")
                }
            ]
        };

        string md = SnapshotExporter.ExportEnvironmentDiffAsMarkdown(diff);

        Assert.Contains("# Environment Diff Report", md);
        Assert.Contains("Modified", md);
        Assert.Contains("Order", md);
    }
}
