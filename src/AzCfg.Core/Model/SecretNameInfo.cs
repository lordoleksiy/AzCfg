namespace AzCfg.Core.Model;

/// <summary>
/// A Key Vault secret's name and enabled flag, and when its current version was last updated (<c>null</c> when the store does
/// not say); never a value or a version.
/// </summary>
public sealed record SecretNameInfo(string Name, bool Enabled)
{
    public DateTimeOffset? UpdatedOn { get; init; }
}
