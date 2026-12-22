using AzCfg.Core.Health;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Map;

/// <summary>A vault of the "unreferenced secrets" view; a vault that could not be listed has a <see cref="Reason"/> and no names.</summary>
public sealed record MapUnreferencedVault(string Host, bool Available, string? Reason, int SecretCount, IReadOnlyList<SecretNameInfo> Names)
{
    public int UnreferencedCount => Names.Count;
}
