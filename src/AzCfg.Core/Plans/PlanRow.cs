using AzCfg.Core.Model;

namespace AzCfg.Core.Plans;

/// <summary>What the evaluator works out about one row before it decides its status (ADR 0024 D2, D3).</summary>
internal sealed class PlanRow
{
    public required PlanFileRow File { get; init; }

    public PlanInput? Input { get; init; }

    /// <summary>The copy a read sees, and the one a write changes (<c>null</c> when it lives only under another label).</summary>
    public ConfigEntry? Copy { get; init; }

    public ConfigEntry? Writable { get; init; }

    /// <summary>After raising: the file, the key name, a reference or the target says secret.</summary>
    public bool Sensitive { get; init; }

    /// <summary>Sensitive only by its name: a typed value may be kept plain.</summary>
    public bool CanKeepPlain { get; init; }

    public PlanWrite Write { get; init; }

    /// <summary>The plain value that is written (<see cref="PlanWrite.Plain"/> only); <c>null</c> = still unknown.</summary>
    public string? PlainValue { get; init; }

    /// <summary>The value to write to Key Vault (<see cref="PlanWrite.Secret"/> only); in memory, never shown.</summary>
    public SecretString? SecretValue { get; init; }

    /// <summary>The secret the row names (file, or the one a delete releases): what <c>expected.secret</c> and <see cref="Now"/> describe.</summary>
    public string? OwnName { get; init; }

    public Uri? OwnVault { get; init; }

    public SecretState OwnState { get; init; } = SecretState.Unknown;

    /// <summary>The secret written or linked; differs from the own one only for a <see cref="PlanInput.Link"/>.</summary>
    public string? WriteName { get; init; }

    public Uri? WriteVault { get; init; }

    public SecretState WriteState { get; init; } = SecretState.Unknown;

    public bool VaultUnknown { get; init; }

    public bool VaultMismatch { get; init; }

    public bool Duplicate { get; set; }

    public required PlanExpected Now { get; init; }
}
