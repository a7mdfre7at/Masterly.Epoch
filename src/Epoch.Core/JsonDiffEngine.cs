using System.Text.Json;

namespace Epoch.Core;

/// <summary>
/// Deep structural JSON diff engine with array-aware comparison,
/// nested object traversal, and semantic patch generation.
/// </summary>
public static class JsonDiffEngine
{
    /// <summary>Compute a deep structural diff between two JSON strings.</summary>
    public static JsonDiffResult ComputeDiff(string? fromJson, string? toJson)
    {
        JsonElement? fromEl = string.IsNullOrEmpty(fromJson) ? null : JsonDocument.Parse(fromJson).RootElement;
        JsonElement? toEl = string.IsNullOrEmpty(toJson) ? null : JsonDocument.Parse(toJson).RootElement;

        List<JsonDiffEntry> entries = [];
        CompareElements(fromEl, toEl, "$", entries);

        return new JsonDiffResult
        {
            Entries = entries,
            TotalChanges = entries.Count,
            Additions = entries.Count(e => e.Operation == DiffOperation.Added),
            Removals = entries.Count(e => e.Operation == DiffOperation.Removed),
            Modifications = entries.Count(e => e.Operation == DiffOperation.Modified),
            ArrayChanges = entries.Count(e => e.Operation == DiffOperation.ArrayItemAdded
                                           || e.Operation == DiffOperation.ArrayItemRemoved
                                           || e.Operation == DiffOperation.ArrayItemMoved)
        };
    }

    /// <summary>Generate RFC 6902 JSON Patch operations from diff.</summary>
    public static IReadOnlyList<JsonPatchOperation> GeneratePatch(JsonDiffResult diff)
    {
        List<JsonPatchOperation> ops = [];

        foreach (JsonDiffEntry entry in diff.Entries.OrderBy(e => e.Path))
        {
            switch (entry.Operation)
            {
                case DiffOperation.Added:
                case DiffOperation.ArrayItemAdded:
                    ops.Add(new JsonPatchOperation("add", entry.Path, entry.NewValue));
                    break;
                case DiffOperation.Removed:
                case DiffOperation.ArrayItemRemoved:
                    ops.Add(new JsonPatchOperation("remove", entry.Path, null));
                    break;
                case DiffOperation.Modified:
                    ops.Add(new JsonPatchOperation("replace", entry.Path, entry.NewValue));
                    break;
                case DiffOperation.ArrayItemMoved:
                    ops.Add(new JsonPatchOperation("move", entry.Path, entry.NewValue));
                    break;
            }
        }

        return ops;
    }

    private static void CompareElements(
        JsonElement? from, JsonElement? to, string path, List<JsonDiffEntry> entries)
    {
        if (from is null && to is null) return;

        if (from is null)
        {
            entries.Add(new JsonDiffEntry(path, DiffOperation.Added, null,
                to!.Value.ToString(), to!.Value.ValueKind.ToString()));
            return;
        }

        if (to is null)
        {
            entries.Add(new JsonDiffEntry(path, DiffOperation.Removed,
                from!.Value.ToString(), null, from!.Value.ValueKind.ToString()));
            return;
        }

        JsonElement f = from.Value;
        JsonElement t = to.Value;

        if (f.ValueKind != t.ValueKind)
        {
            entries.Add(new JsonDiffEntry(path, DiffOperation.Modified,
                f.ToString(), t.ToString(), $"{f.ValueKind} -> {t.ValueKind}"));
            return;
        }

        switch (f.ValueKind)
        {
            case JsonValueKind.Object:
                CompareObjects(f, t, path, entries);
                break;
            case JsonValueKind.Array:
                CompareArrays(f, t, path, entries);
                break;
            default:
                if (f.ToString() != t.ToString())
                {
                    entries.Add(new JsonDiffEntry(path, DiffOperation.Modified,
                        f.ToString(), t.ToString(), f.ValueKind.ToString()));
                }
                break;
        }
    }

    private static void CompareObjects(
        JsonElement from, JsonElement to, string path, List<JsonDiffEntry> entries)
    {
        HashSet<string> allKeys = [];

        foreach (JsonProperty prop in from.EnumerateObject())
            allKeys.Add(prop.Name);
        foreach (JsonProperty prop in to.EnumerateObject())
            allKeys.Add(prop.Name);

        foreach (string key in allKeys.OrderBy(k => k))
        {
            string childPath = $"{path}.{key}";
            bool fromHas = from.TryGetProperty(key, out JsonElement fromVal);
            bool toHas = to.TryGetProperty(key, out JsonElement toVal);

            if (fromHas && toHas)
                CompareElements(fromVal, toVal, childPath, entries);
            else if (fromHas)
                CompareElements(fromVal, null, childPath, entries);
            else
                CompareElements(null, toVal, childPath, entries);
        }
    }

    private static void CompareArrays(
        JsonElement from, JsonElement to, string path, List<JsonDiffEntry> entries)
    {
        int fromLen = from.GetArrayLength();
        int toLen = to.GetArrayLength();

        // Try identity-based matching first (objects with "id" or "Id" fields)
        if (TryCompareArrayByIdentity(from, to, path, entries))
            return;

        // Fallback: positional comparison
        int maxLen = Math.Max(fromLen, toLen);
        for (int i = 0; i < maxLen; i++)
        {
            string itemPath = $"{path}[{i}]";

            if (i < fromLen && i < toLen)
            {
                CompareElements(from[i], to[i], itemPath, entries);
            }
            else if (i < fromLen)
            {
                entries.Add(new JsonDiffEntry(itemPath, DiffOperation.ArrayItemRemoved,
                    from[i].ToString(), null, "ArrayItem"));
            }
            else
            {
                entries.Add(new JsonDiffEntry(itemPath, DiffOperation.ArrayItemAdded,
                    null, to[i].ToString(), "ArrayItem"));
            }
        }
    }

    private static bool TryCompareArrayByIdentity(
        JsonElement from, JsonElement to, string path, List<JsonDiffEntry> entries)
    {
        // Only works when array items are objects with identifiable keys
        string[] idKeys = ["id", "Id", "ID", "key", "Key"];
        string? idKey = null;

        foreach (JsonElement item in from.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) return false;
            idKey = idKeys.FirstOrDefault(k => item.TryGetProperty(k, out _));
            if (idKey is not null) break;
        }

        if (idKey is null) return false;

        Dictionary<string, JsonElement> fromItems = [];
        Dictionary<string, JsonElement> toItems = [];
        List<string> fromOrder = [];
        List<string> toOrder = [];

        foreach (JsonElement item in from.EnumerateArray())
        {
            if (!item.TryGetProperty(idKey, out JsonElement idEl)) return false;
            string id = idEl.ToString();
            fromItems[id] = item;
            fromOrder.Add(id);
        }

        foreach (JsonElement item in to.EnumerateArray())
        {
            if (!item.TryGetProperty(idKey, out JsonElement idEl)) return false;
            string id = idEl.ToString();
            toItems[id] = item;
            toOrder.Add(id);
        }

        HashSet<string> allIds = [.. fromItems.Keys, .. toItems.Keys];

        foreach (string id in allIds)
        {
            string itemPath = $"{path}[{idKey}={id}]";
            bool inFrom = fromItems.TryGetValue(id, out JsonElement fItem);
            bool inTo = toItems.TryGetValue(id, out JsonElement tItem);

            if (inFrom && inTo)
            {
                // Check if moved
                int fromIdx = fromOrder.IndexOf(id);
                int toIdx = toOrder.IndexOf(id);
                if (fromIdx != toIdx)
                {
                    entries.Add(new JsonDiffEntry(itemPath, DiffOperation.ArrayItemMoved,
                        $"index:{fromIdx}", $"index:{toIdx}", "ArrayItem"));
                }

                CompareElements(fItem, tItem, itemPath, entries);
            }
            else if (inFrom)
            {
                entries.Add(new JsonDiffEntry(itemPath, DiffOperation.ArrayItemRemoved,
                    fItem.ToString(), null, "ArrayItem"));
            }
            else
            {
                entries.Add(new JsonDiffEntry(itemPath, DiffOperation.ArrayItemAdded,
                    null, tItem.ToString(), "ArrayItem"));
            }
        }

        return true;
    }
}

public sealed record JsonDiffResult
{
    public required IReadOnlyList<JsonDiffEntry> Entries { get; init; }
    public required int TotalChanges { get; init; }
    public required int Additions { get; init; }
    public required int Removals { get; init; }
    public required int Modifications { get; init; }
    public required int ArrayChanges { get; init; }
}

public sealed record JsonDiffEntry(
    string Path,
    DiffOperation Operation,
    string? OldValue,
    string? NewValue,
    string ValueType);

public sealed record JsonPatchOperation(string Op, string Path, string? Value);

public enum DiffOperation
{
    Added,
    Removed,
    Modified,
    ArrayItemAdded,
    ArrayItemRemoved,
    ArrayItemMoved
}
