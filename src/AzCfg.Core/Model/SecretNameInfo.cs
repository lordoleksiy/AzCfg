namespace AzCfg.Core.Model;

/// <summary>A Key Vault secret's name and enabled flag; never a value or a version.</summary>
public sealed record SecretNameInfo(string Name, bool Enabled);
