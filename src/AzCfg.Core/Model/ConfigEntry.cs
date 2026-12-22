namespace AzCfg.Core.Model;

/// <summary>
/// A single configuration entry. <see cref="Key"/> is the configuration path without the scope prefix
/// (e.g. <c>ConnectionStrings:Crm</c>); the App Configuration store key is built via
/// <see cref="Mapping.KeyMapper.ToStoreKey"/>. <see cref="Label"/> is the App Configuration label of the setting
/// (<c>null</c> = no label); writes target exactly this label (ADR 0008). <see cref="ContentType"/> and <see cref="Tags"/> are the
/// setting's metadata as read (<c>null</c> = none); an update writes them back unchanged (ADR 0018 amendment 1).
/// </summary>
public sealed record ConfigEntry(string Key, ConfigScope Scope, ConfigValue Value, string? ETag = null, string? Label = null)
{
    /// <summary>Content type of a plain setting; <c>null</c> for none and for Key Vault references (the store owns theirs).</summary>
    public string? ContentType { get; init; }

    /// <summary>Tags of the setting; <c>null</c> (never empty) when it has none.</summary>
    public IReadOnlyDictionary<string, string>? Tags { get; init; }
}
