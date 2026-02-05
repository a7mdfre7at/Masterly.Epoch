using Epoch.Core;

namespace Epoch.Tests;

public class JsonDiffEngineTests
{
    [Fact]
    public void ComputeDiff_DetectsAddedProperty()
    {
        string from = """{"Name":"Alice"}""";
        string to = """{"Name":"Alice","Age":30}""";

        JsonDiffResult diff = JsonDiffEngine.ComputeDiff(from, to);

        Assert.Equal(1, diff.Additions);
        Assert.Contains(diff.Entries, e => e.Path == "$.Age" && e.Operation == DiffOperation.Added);
    }

    [Fact]
    public void ComputeDiff_DetectsRemovedProperty()
    {
        string from = """{"Name":"Alice","Age":30}""";
        string to = """{"Name":"Alice"}""";

        JsonDiffResult diff = JsonDiffEngine.ComputeDiff(from, to);

        Assert.Equal(1, diff.Removals);
        Assert.Contains(diff.Entries, e => e.Path == "$.Age" && e.Operation == DiffOperation.Removed);
    }

    [Fact]
    public void ComputeDiff_DetectsModifiedProperty()
    {
        string from = """{"Name":"Alice","Age":30}""";
        string to = """{"Name":"Alice","Age":31}""";

        JsonDiffResult diff = JsonDiffEngine.ComputeDiff(from, to);

        Assert.Equal(1, diff.Modifications);
        Assert.Contains(diff.Entries, e => e.Path == "$.Age" && e.Operation == DiffOperation.Modified);
    }

    [Fact]
    public void ComputeDiff_HandlesNestedObjects()
    {
        string from = """{"User":{"Name":"Alice","Address":{"City":"NYC"}}}""";
        string to = """{"User":{"Name":"Alice","Address":{"City":"LA"}}}""";

        JsonDiffResult diff = JsonDiffEngine.ComputeDiff(from, to);

        Assert.Equal(1, diff.TotalChanges);
        Assert.Contains(diff.Entries, e => e.Path == "$.User.Address.City");
    }

    [Fact]
    public void ComputeDiff_HandlesArrayAddition()
    {
        string from = """{"Items":[1,2]}""";
        string to = """{"Items":[1,2,3]}""";

        JsonDiffResult diff = JsonDiffEngine.ComputeDiff(from, to);

        Assert.True(diff.ArrayChanges > 0 || diff.Additions > 0);
    }

    [Fact]
    public void ComputeDiff_HandleIdentityBasedArrayComparison()
    {
        string from = """{"Items":[{"id":1,"name":"A"},{"id":2,"name":"B"}]}""";
        string to = """{"Items":[{"id":1,"name":"A"},{"id":2,"name":"C"},{"id":3,"name":"D"}]}""";

        JsonDiffResult diff = JsonDiffEngine.ComputeDiff(from, to);

        // Should detect that id=2 was modified and id=3 was added
        Assert.True(diff.TotalChanges >= 2);
    }

    [Fact]
    public void ComputeDiff_HandlesNullFrom()
    {
        JsonDiffResult diff = JsonDiffEngine.ComputeDiff(null, """{"Name":"Alice"}""");

        Assert.Equal(1, diff.Additions);
    }

    [Fact]
    public void ComputeDiff_HandlesNullTo()
    {
        JsonDiffResult diff = JsonDiffEngine.ComputeDiff("""{"Name":"Alice"}""", null);

        Assert.Equal(1, diff.Removals);
    }

    [Fact]
    public void ComputeDiff_NoDifferences_ReturnsEmpty()
    {
        string json = """{"Name":"Alice","Age":30}""";

        JsonDiffResult diff = JsonDiffEngine.ComputeDiff(json, json);

        Assert.Equal(0, diff.TotalChanges);
    }

    [Fact]
    public void ComputeDiff_DetectsTypeChange()
    {
        string from = """{"Value":"42"}""";
        string to = """{"Value":42}""";

        JsonDiffResult diff = JsonDiffEngine.ComputeDiff(from, to);

        Assert.True(diff.TotalChanges > 0);
    }

    [Fact]
    public void GeneratePatch_ProducesCorrectOperations()
    {
        string from = """{"Name":"Alice","Age":30}""";
        string to = """{"Name":"Bob","Age":30,"Email":"bob@test.com"}""";

        JsonDiffResult diff = JsonDiffEngine.ComputeDiff(from, to);
        IReadOnlyList<JsonPatchOperation> patch = JsonDiffEngine.GeneratePatch(diff);

        Assert.Contains(patch, p => p.Op == "replace" && p.Path == "$.Name");
        Assert.Contains(patch, p => p.Op == "add" && p.Path == "$.Email");
    }
}
