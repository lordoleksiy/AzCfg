using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Ui.Application.Sync;

/// <summary>
/// One planned change. <see cref="Key"/> = <c>(After ?? Before)?.Key</c>, or the <see cref="SecretName"/> for a
/// CreateSecret awaiting a vault (<see cref="AwaitsVault"/>). <see cref="Before"/>/<see cref="After"/> only for plain values.
/// </summary>
public sealed record ChangeRow(string Key, ChangeKind Kind, ConfigScope Scope, bool IsSecret, string? Before, string? After, string? SecretName, bool AwaitsVault, bool IsReference = false)
{
    /// <summary>Written to or pointing at Key Vault: a new secret or a Key Vault reference (shows the "Key Vault" badge).</summary>
    public bool IsKeyVault => IsSecret || IsReference || Kind == ChangeKind.CreateSecret;

    /// <summary>
    /// A new secret of a shared values/secrets target whose key is known (a vault is chosen): it can be pushed as a plain value instead
    /// (<c>PushSource.LocalFiles.KeepPlain</c>, ADR 0018 amendment 1, A1).
    /// </summary>
    public bool CanKeepPlain { get; init; }
}
