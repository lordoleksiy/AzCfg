using AzCfg.Core.Model;

namespace AzCfg.Infrastructure.InMemory;

/// <summary>One App Configuration setting held by <see cref="InMemoryAppConfig"/>: full store key, label (<c>null</c> = no label), value and ETag.</summary>
public sealed record RemoteSetting(string Key, string? Label, ConfigValue Value, string ETag)
{
    /// <summary>Content type of a plain setting (<c>null</c> = none; a reference has the reference content type, not stored here).</summary>
    public string? ContentType { get; init; }

    /// <summary>Tags of the setting; <c>null</c> when it has none.</summary>
    public IReadOnlyDictionary<string, string>? Tags { get; init; }

    /// <summary>The plain text value, or <c>null</c> for a Key Vault reference.</summary>
    public string? Text => (Value as ConfigValue.Plain)?.Value;
}
