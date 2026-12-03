namespace AzCfg.Core.Model;

/// <summary>The secret names of the vault an environment's new references point at; <see cref="Vault"/> is <c>null</c> (and <see cref="Names"/> empty) when no vault is known.</summary>
public sealed record SecretNameList(Uri? Vault, IReadOnlyList<SecretNameInfo> Names);
