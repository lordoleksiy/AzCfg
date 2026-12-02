using AzCfg.Core.Model;
using AzCfg.Core.Security;

namespace AzCfg.Core.Sync;

/// <summary>
/// Rules of a git-tracked <see cref="LocalTargetKind.AppSettings"/> values target (ADR 0017 D2, D3, D5). A key of the file is
/// <b>managed</b> when the remote or a snapshot knows it; every other key (<c>Logging:*</c>, <c>AllowedHosts</c>, …) is
/// unmanaged: never pulled over, never removed, never pushed unless selected. A file value of a key known as a Key Vault
/// reference is ignored (never pushed, never treated as the secret). Warnings name keys or the file, never values.
/// </summary>
internal static class TrackedFile
{
    public static bool IsTracked(LocalTargetBinding target) => target.Kind == LocalTargetKind.AppSettings;

    /// <summary>
    /// Splits the file's values: managed values (what sync compares), unmanaged keys (ordinal) and a
    /// <see cref="SyncWarningKind.SecretKeyInTrackedFile"/> warning per value whose key is in <paramref name="secretKeys"/>.
    /// </summary>
    public static TrackedSplit Split(IReadOnlyList<LocalValue> file, IReadOnlySet<string> managed, IReadOnlySet<string> secretKeys)
    {
        List<LocalValue> values = [];
        List<string> localOnly = [];
        List<SyncWarning> warnings = [];
        foreach (var value in file)
        {
            if (secretKeys.Contains(value.Key))
            {
                warnings.Add(SecretKey(value.Key));
            }
            else if (managed.Contains(value.Key))
            {
                values.Add(value);
            }
            else
            {
                localOnly.Add(value.Key);
            }
        }

        return new(values, [.. localOnly.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], warnings);
    }

    /// <summary>
    /// The patch that brings <paramref name="file"/> to <paramref name="set"/> and removes <paramref name="remove"/>: only values
    /// that differ (value or scope) and only keys the file has. Empty when nothing changes.
    /// </summary>
    public static LocalPatch Patch(IReadOnlyList<LocalValue> file, IEnumerable<LocalValue> set, IEnumerable<string> remove)
    {
        var current = new Dictionary<string, LocalValue>(StringComparer.Ordinal);
        foreach (var value in file)
        {
            current.TryAdd(value.Key, value);
        }

        return new(
            [.. set.Where(v => !current.TryGetValue(v.Key, out var old) || old != v)],
            [.. remove.Where(current.ContainsKey).Distinct(StringComparer.Ordinal)]);
    }

    public static bool IsEmpty(LocalPatch patch) => patch.Set.Count == 0 && patch.Remove.Count == 0;

    public static SyncWarning Changed(LocalTargetBinding target) => new(
        SyncWarningKind.TrackedFileChanged,
        target.ResolvedFileName,
        $"{target.ResolvedFileName} is tracked by git and was changed: commit or revert {target.ResolvedFileName}.");

    public static SyncWarning SecretKey(string key) => new(
        SyncWarningKind.SecretKeyInTrackedFile,
        key,
        $"'{key}' is a Key Vault reference; its value in the tracked appsettings file is ignored and never pushed. Remove it from the file.");

    /// <summary>A <see cref="SyncWarningKind.SecretLikeKeyInTrackedFile"/> warning for each key that <see cref="SecretLikeKey.IsSecretLike"/>.</summary>
    public static IEnumerable<SyncWarning> SecretLike(IEnumerable<LocalValue> written) => written
        .Where(v => SecretLikeKey.IsSecretLike(v.Key))
        .Select(v => new SyncWarning(
            SyncWarningKind.SecretLikeKeyInTrackedFile,
            v.Key,
            $"'{v.Key}' looks like a secret but is a plain value written to a tracked appsettings file; store it in Key Vault."));
}
