using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Epoch.Core;

/// <summary>
/// GDPR-compliant field-level data redaction engine.
/// Supports configurable redaction policies per entity type and field,
/// with multiple redaction strategies (mask, hash, remove, tokenize).
/// </summary>
public sealed class RedactionEngine
{
    private readonly List<RedactionPolicy> _policies = [];

    public RedactionEngine AddPolicy(RedactionPolicy policy)
    {
        _policies.Add(policy);
        return this;
    }

    /// <summary>Redact a JSON state string according to configured policies.</summary>
    public string Redact(string entityType, string jsonState)
    {
        List<RedactionPolicy> applicable = _policies
            .Where(p => p.EntityType == "*" || p.EntityType == entityType)
            .ToList();

        if (applicable.Count == 0) return jsonState;

        JsonNode? node = JsonNode.Parse(jsonState);
        if (node is not JsonObject obj) return jsonState;

        foreach (RedactionPolicy policy in applicable)
        {
            ApplyPolicy(obj, policy, "");
        }

        return obj.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    /// <summary>Redact all events for an entity (for GDPR right-to-be-forgotten).</summary>
    public IReadOnlyList<StateChangeEvent> RedactEvents(
        string entityType, IReadOnlyList<StateChangeEvent> events)
    {
        return events.Select(e => new StateChangeEvent
        {
            Id = e.Id,
            EntityType = e.EntityType,
            EntityId = e.EntityId,
            ChangeType = e.ChangeType,
            PreviousState = e.PreviousState is not null ? Redact(entityType, e.PreviousState) : null,
            CurrentState = Redact(entityType, e.CurrentState),
            ChangedProperties = e.ChangedProperties,
            OccurredAt = e.OccurredAt,
            CorrelationId = e.CorrelationId,
            CausationId = e.CausationId,
            UserId = e.UserId,
            RequestId = e.RequestId
        }).ToList();
    }

    /// <summary>Check which fields would be redacted for a given entity type.</summary>
    public IReadOnlyList<RedactionPreview> Preview(string entityType, string jsonState)
    {
        List<RedactionPolicy> applicable = _policies
            .Where(p => p.EntityType == "*" || p.EntityType == entityType)
            .ToList();

        List<RedactionPreview> previews = [];
        JsonNode? node = JsonNode.Parse(jsonState);
        if (node is not JsonObject obj) return previews;

        foreach (RedactionPolicy policy in applicable)
        {
            foreach (string field in policy.Fields)
            {
                if (obj.TryGetPropertyValue(field, out JsonNode? val) && val is not null)
                {
                    previews.Add(new RedactionPreview
                    {
                        FieldPath = field,
                        OriginalValue = val.ToString(),
                        RedactedValue = ApplyStrategy(val.ToString(), policy.Strategy),
                        Strategy = policy.Strategy
                    });
                }
            }
        }

        return previews;
    }

    private void ApplyPolicy(JsonObject obj, RedactionPolicy policy, string prefix)
    {
        foreach (string field in policy.Fields)
        {
            // Support nested paths like "Address.Street"
            string[] parts = field.Split('.');
            ApplyToPath(obj, parts, 0, policy.Strategy);
        }

        // Apply regex pattern matching
        if (policy.FieldPattern is not null)
        {
            Regex regex = new(policy.FieldPattern, RegexOptions.Compiled);
            List<string> matchingKeys = obj
                .Select(kvp => kvp.Key)
                .Where(k => regex.IsMatch(k))
                .ToList();

            foreach (string key in matchingKeys)
            {
                if (obj[key] is JsonValue val)
                    obj[key] = JsonValue.Create(ApplyStrategy(val.ToString(), policy.Strategy));
            }
        }
    }

    private static void ApplyToPath(JsonObject obj, string[] path, int depth, RedactionStrategy strategy)
    {
        if (depth >= path.Length) return;

        string key = path[depth];

        if (!obj.TryGetPropertyValue(key, out JsonNode? node) || node is null)
            return;

        if (depth == path.Length - 1)
        {
            // Leaf — redact
            obj[key] = JsonValue.Create(ApplyStrategy(node.ToString(), strategy));
        }
        else if (node is JsonObject nestedObj)
        {
            ApplyToPath(nestedObj, path, depth + 1, strategy);
        }
    }

    private static string ApplyStrategy(string value, RedactionStrategy strategy) => strategy switch
    {
        RedactionStrategy.Mask => MaskValue(value),
        RedactionStrategy.Hash => HashValue(value),
        RedactionStrategy.Remove => "[REDACTED]",
        RedactionStrategy.Tokenize => TokenizeValue(value),
        RedactionStrategy.PartialMask => PartialMask(value),
        _ => "[REDACTED]"
    };

    private static string MaskValue(string value)
    {
        if (value.Length <= 2) return "**";
        return new string('*', value.Length);
    }

    private static string HashValue(string value)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return $"SHA256:{Convert.ToHexStringLower(hash)[..16]}";
    }

    private static string TokenizeValue(string value)
    {
        // Deterministic token based on value hash — allows correlation without revealing data
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        Guid token = new(hash[..16]);
        return $"TOK:{token:N}";
    }

    private static string PartialMask(string value)
    {
        if (value.Length <= 4) return "****";
        // Show first and last 2 chars
        return $"{value[..2]}{"".PadLeft(value.Length - 4, '*')}{value[^2..]}";
    }
}

public sealed record RedactionPolicy
{
    public required string EntityType { get; init; }
    public required IReadOnlyList<string> Fields { get; init; }
    public required RedactionStrategy Strategy { get; init; }
    public string? FieldPattern { get; init; }
}

public sealed record RedactionPreview
{
    public required string FieldPath { get; init; }
    public required string OriginalValue { get; init; }
    public required string RedactedValue { get; init; }
    public required RedactionStrategy Strategy { get; init; }
}

public enum RedactionStrategy
{
    Mask,
    Hash,
    Remove,
    Tokenize,
    PartialMask
}
