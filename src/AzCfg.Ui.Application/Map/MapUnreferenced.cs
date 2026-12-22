using AzCfg.Core.Health;
using AzCfg.Core.Map;

namespace AzCfg.Ui.Application.Map;

/// <summary>
/// The "unreferenced secrets" view (ADR 0023 D6): per vault the names nothing read references. <see cref="UnreadWarning"/> is set when a
/// source could not be read: the listed secrets may be referenced there. The word "unused" is never used.
/// </summary>
public sealed record MapUnreferenced(IReadOnlyList<MapUnreferencedVault> Vaults, string? UnreadWarning)
{
    public int TotalCount => Vaults.Sum(v => v.UnreferencedCount);

    public static MapUnreferenced From(MapSecrets secrets) =>
        new([.. secrets.Vaults.Select(v => new MapUnreferencedVault(v.Vault.Host, v.Access == EnvironmentAccess.Ok, v.Reason, v.SecretCount,
            [.. v.Unreferenced.OrderBy(n => n.Name, StringComparer.Ordinal)]))],
            secrets.Unread.Count == 0
                ? null
                : $"Could not read {string.Join(", ", secrets.Unread)}. The listed secrets may be referenced there.");
}
