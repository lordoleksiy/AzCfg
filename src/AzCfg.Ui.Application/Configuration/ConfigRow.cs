using AzCfg.Core.Duplicates;
using AzCfg.Core.Sync;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>
/// One key of a Browse view; <see cref="Status"/> is null in remote-only views and for ignored keys. ADR 0020 D1 additions:
/// <see cref="IsUnmanaged"/> (a key of a tracked appsettings file the binding does not manage, ADR 0017 D3), <see cref="OverriddenBy"/>
/// (file of the layer that wins; never a blocker), <see cref="CaseMismatch"/> (another key that differs only in case),
/// <see cref="Copies"/> (same-layer duplicates, blocks push) and <see cref="HasProblem"/> (a health problem names the key).
/// </summary>
public sealed record ConfigRow(string Key, DiffKind? Status, bool IsSecret, bool IsIgnored, LocalCell? Local, RemoteCell? Remote)
{
    public bool IsUnmanaged { get; init; }

    public string? OverriddenBy { get; init; }

    public string? CaseMismatch { get; init; }

    public LocalCopies? Copies { get; init; }

    public bool HasProblem { get; init; }
}
