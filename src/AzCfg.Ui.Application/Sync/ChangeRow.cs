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

    /// <summary>What the apply does with the secret (ADR 0018 amendment 2, B1); <c>null</c> for a change without one, or while no vault is known.</summary>
    public SecretAction? Action { get; init; }

    /// <summary>Host of the secret's vault when <see cref="Action"/> is set.</summary>
    public string? Vault { get; init; }

    /// <summary>The locally deleted key whose secret this new key references (a rename pair).</summary>
    public string? RenamedFrom { get; init; }

    /// <summary>The key does not exist yet in the target (the plan has no entry before the change).</summary>
    public bool IsNewKey { get; init; }

    /// <summary>A new key whose reference was linked by itself (a known secret has the same value): it can be switched to "create new".</summary>
    public bool IsAutoLinked => Action == SecretAction.LinkExisting && IsNewKey && Kind == ChangeKind.Add;

    /// <summary>A new secret whose value would be written to Key Vault and that already has a vault (it can be switched to "link to existing").</summary>
    public bool CanLinkExisting => Kind == ChangeKind.CreateSecret && !AwaitsVault;
}
