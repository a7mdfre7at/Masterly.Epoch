using Epoch.Core;

namespace Epoch.Tests;

public class RedactionEngineTests
{
    [Fact]
    public void Redact_MasksFields()
    {
        RedactionEngine engine = new();
        engine.AddPolicy(new RedactionPolicy
        {
            EntityType = "User",
            Fields = ["Email", "Phone"],
            Strategy = RedactionStrategy.Mask
        });

        string result = engine.Redact("User", """{"Name":"Alice","Email":"alice@test.com","Phone":"555-1234"}""");

        Assert.DoesNotContain("alice@test.com", result);
        Assert.DoesNotContain("555-1234", result);
        Assert.Contains("Name", result);
    }

    [Fact]
    public void Redact_HashesFields()
    {
        RedactionEngine engine = new();
        engine.AddPolicy(new RedactionPolicy
        {
            EntityType = "User",
            Fields = ["SSN"],
            Strategy = RedactionStrategy.Hash
        });

        string result = engine.Redact("User", """{"Name":"Alice","SSN":"123-45-6789"}""");

        Assert.DoesNotContain("123-45-6789", result);
        Assert.Contains("SHA256:", result);
    }

    [Fact]
    public void Redact_RemovesFields()
    {
        RedactionEngine engine = new();
        engine.AddPolicy(new RedactionPolicy
        {
            EntityType = "User",
            Fields = ["Password"],
            Strategy = RedactionStrategy.Remove
        });

        string result = engine.Redact("User", """{"Name":"Alice","Password":"secret123"}""");

        Assert.DoesNotContain("secret123", result);
        Assert.Contains("[REDACTED]", result);
    }

    [Fact]
    public void Redact_TokenizesFields()
    {
        RedactionEngine engine = new();
        engine.AddPolicy(new RedactionPolicy
        {
            EntityType = "User",
            Fields = ["Email"],
            Strategy = RedactionStrategy.Tokenize
        });

        string result = engine.Redact("User", """{"Email":"alice@test.com"}""");

        Assert.DoesNotContain("alice@test.com", result);
        Assert.Contains("TOK:", result);
    }

    [Fact]
    public void Redact_PartialMasksFields()
    {
        RedactionEngine engine = new();
        engine.AddPolicy(new RedactionPolicy
        {
            EntityType = "User",
            Fields = ["CreditCard"],
            Strategy = RedactionStrategy.PartialMask
        });

        string result = engine.Redact("User", """{"CreditCard":"4111222233334444"}""");

        Assert.DoesNotContain("4111222233334444", result);
        // Should show first and last 2 chars
        Assert.Contains("41", result);
        Assert.Contains("44", result);
    }

    [Fact]
    public void Redact_HandlesNestedPaths()
    {
        RedactionEngine engine = new();
        engine.AddPolicy(new RedactionPolicy
        {
            EntityType = "User",
            Fields = ["Address.Street"],
            Strategy = RedactionStrategy.Remove
        });

        string result = engine.Redact("User", """{"Name":"Alice","Address":{"Street":"123 Main St","City":"NYC"}}""");

        Assert.DoesNotContain("123 Main St", result);
        Assert.Contains("NYC", result);
    }

    [Fact]
    public void Redact_WildcardEntityType()
    {
        RedactionEngine engine = new();
        engine.AddPolicy(new RedactionPolicy
        {
            EntityType = "*",
            Fields = ["Password"],
            Strategy = RedactionStrategy.Remove
        });

        string result = engine.Redact("AnyEntity", """{"Password":"secret"}""");

        Assert.DoesNotContain("secret", result);
    }

    [Fact]
    public void Redact_RegexFieldPattern()
    {
        RedactionEngine engine = new();
        engine.AddPolicy(new RedactionPolicy
        {
            EntityType = "User",
            Fields = [],
            Strategy = RedactionStrategy.Mask,
            FieldPattern = "(?i)(email|phone|ssn)"
        });

        string result = engine.Redact("User", """{"Name":"Alice","Email":"a@b.com","Phone":"555"}""");

        Assert.DoesNotContain("a@b.com", result);
        Assert.DoesNotContain("555", result);
        Assert.Contains("Alice", result);
    }

    [Fact]
    public void Preview_ShowsWhatWouldBeRedacted()
    {
        RedactionEngine engine = new();
        engine.AddPolicy(new RedactionPolicy
        {
            EntityType = "User",
            Fields = ["Email"],
            Strategy = RedactionStrategy.Hash
        });

        IReadOnlyList<RedactionPreview> previews = engine.Preview("User", """{"Email":"alice@test.com"}""");

        Assert.Single(previews);
        Assert.Equal("Email", previews[0].FieldPath);
        Assert.Equal("alice@test.com", previews[0].OriginalValue);
        Assert.Contains("SHA256:", previews[0].RedactedValue);
    }

    [Fact]
    public void RedactEvents_RedactsAllEventsInList()
    {
        RedactionEngine engine = new();
        engine.AddPolicy(new RedactionPolicy
        {
            EntityType = "User",
            Fields = ["Email"],
            Strategy = RedactionStrategy.Remove
        });

        List<StateChangeEvent> events =
        [
            new StateChangeEvent
            {
                Id = Guid.NewGuid(), EntityType = "User", EntityId = "1",
                ChangeType = ChangeType.Created, PreviousState = null,
                CurrentState = """{"Email":"alice@test.com"}""",
                ChangedProperties = "[]", OccurredAt = DateTime.UtcNow
            }
        ];

        IReadOnlyList<StateChangeEvent> redacted = engine.RedactEvents("User", events);

        Assert.Single(redacted);
        Assert.DoesNotContain("alice@test.com", redacted[0].CurrentState);
    }
}
