using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Features.Browse;

/// <summary>Small pure helpers over <see cref="ConfigRow"/> shared by the Browse view, menu and inspector.</summary>
public static class BrowseRows
{
    /// <summary>The remote scope, else the local one, else service.</summary>
    public static ConfigScope ScopeOf(ConfigRow row) => row.Remote?.Scope ?? row.Local?.Scope ?? ConfigScope.Service;

    public static DraftKey DraftKeyOf(ConfigRow row) => new(ScopeOf(row), row.Key);

    /// <summary>The Azure value of a plain key; null for a secret or a missing key.</summary>
    public static string? PlainRemote(ConfigRow row) => row.Remote is { IsSecret: false, Value: { } value } ? value : null;

    /// <summary>The local value of a plain, unmasked key; null otherwise.</summary>
    public static string? PlainLocal(ConfigRow row) => row.Local is { Masked: false, Value: { } value } ? value : null;

    /// <summary>"user-secrets", else the target's file name ("appsettings.local.json", "local.settings.json", "appsettings.json", …).</summary>
    public static string SourceName(LocalTargetBinding target) => LocalSources.Of(target);

    /// <summary>
    /// A key can be deleted from Azure only when Azure has it or the draft adds it; a key only a local file has (e.g. from the
    /// Layers filter) has nothing to delete.
    /// </summary>
    public static bool CanDelete(ConfigRow row, PendingEdit? pending) =>
        row.Remote is { IsSecret: true } or { Value: not null } || pending is { Removed: false };

    /// <summary>
    /// Mark as global / service is offered only for a key with a local value whose file can carry the marker; never for
    /// <c>local.settings.json</c> (ADR 0018 D6: no markers there).
    /// </summary>
    public static bool CanMarkScope(ConfigRow row) => row.Local is { Source.Kind: not LocalTargetKind.LocalSettings };

    /// <summary>The file on disk of a target for "Open in IDE"; null for user-secrets (its file lives outside the project).</summary>
    public static string? FilePathOf(LocalTargetBinding target)
    {
        if (target.Kind == LocalTargetKind.UserSecrets)
        {
            return null;
        }

        var directory = Path.HasExtension(target.ProjectPath) ? Path.GetDirectoryName(target.ProjectPath) : target.ProjectPath;
        return Path.Combine(directory ?? string.Empty, target.ResolvedFileName);
    }

    /// <summary>A copy's value as shown: masked for a secret (ADR 0020), else the plain text.</summary>
    public static string CopyText(AzCfg.Core.Duplicates.LocalCopy copy) => copy.IsSecret ? Ui.Application.Security.SecretPolicy.Mask : copy.Value.Value;

    /// <summary>The <see cref="SyncWarningKind.DuplicateLocalKey"/> message of the key (ADR 0018 D4), else null.</summary>
    public static string? DuplicateWarning(IReadOnlyList<SyncWarning> warnings, string key) =>
        warnings.FirstOrDefault(w => w.Kind == SyncWarningKind.DuplicateLocalKey && w.Key == key)?.Message;

    /// <summary>"vault-host/secret-name" of a Key Vault reference.</summary>
    public static string ReferenceText(RemoteCell cell) =>
        cell.VaultHost is { } host && cell.SecretName is { } name ? $"{host}/{name}" : cell.SecretName ?? "Key Vault secret";

    public static string StatusText(DiffKind? status, bool ignored) =>
        ignored ? "ignored"
        : status switch
        {
            DiffKind.LocalAdded => "Added locally",
            DiffKind.LocalModified => "Modified locally",
            DiffKind.LocalDeleted => "Deleted locally",
            DiffKind.RemoteAdded => "Added in Azure",
            DiffKind.RemoteModified => "Changed in Azure",
            DiffKind.RemoteDeleted => "Deleted in Azure",
            DiffKind.Conflict => "Conflict",
            DiffKind.Unchanged => "In sync",
            _ => "Remote only",
        };
}
