using AzCfg.Core.Health;
using AzCfg.Core.Model;

namespace AzCfg.Core.Map;

/// <summary>A vault and its secrets that nothing read references (names only). A vault that cannot be listed has <c>Access != Ok</c> and no names.</summary>
public sealed record MapVault(Uri Vault, EnvironmentAccess Access, string? Reason, int SecretCount, IReadOnlyList<SecretNameInfo> Unreferenced);
