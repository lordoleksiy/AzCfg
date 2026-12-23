using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;

namespace AzCfg.Core.UseCases;

/// <summary>
/// Compares two sides. <see cref="ConfigComparisonItem.SameSecret"/> is always filled (no secret is read). With
/// <see cref="CompareOptions.SecretValues"/> two environments are also compared by secret value (ADR 0024 D8): a key that is a secret on both
/// sides gets <see cref="SecretValueComparison"/> by fingerprint; one secret that cannot be read makes that key
/// <see cref="SecretValueComparison.Unreadable"/>, never an exception. Two sides that name the same secret are the same without a read.
/// </summary>
public sealed class ConfigComparisonService(ISyncService sync, SecretFingerprints? fingerprints = null) : IConfigComparisonService
{
    public Task<ConfigComparison> CompareAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct) =>
        CompareAsync(binding, left, right, new CompareOptions(), ct);

    public async Task<ConfigComparison> CompareAsync(ProjectBinding binding, CompareSide left, CompareSide right, CompareOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        switch (left, right)
        {
            case (CompareSide.Local, CompareSide.Local):
                throw new ArgumentException("Cannot compare local with local; one side must be an environment.", nameof(right));
            case (CompareSide.Local, CompareSide.Environment r):
                return await CompareLocalAsync(binding, r.Env, localIsLeft: true, ct);
            case (CompareSide.Environment l, CompareSide.Local):
                return await CompareLocalAsync(binding, l.Env, localIsLeft: false, ct);
            case (CompareSide.Environment l, CompareSide.Environment r):
                return await CompareEnvironmentsAsync(binding, l.Env, r.Env, options, ct);
            default:
                throw new ArgumentException("Unknown comparison side.", nameof(left));
        }
    }

    private async Task<ConfigComparison> CompareLocalAsync(ProjectBinding binding, ConfigEnvironment env, bool localIsLeft, CancellationToken ct)
    {
        var diff = await sync.DiffAsync(binding, env, ct);
        // A key only in the base (deleted on both sides, or from an old snapshot) has nothing to compare.
        var items = diff.Items.Where(d => d.Local is not null || d.Remote is not null).Select(d =>
        {
            var local = d.Local is null ? null : Show(d.Local.Value);
            var remote = d.Remote is null ? null : Show(d.Remote.Value);
            var kind = (d.Local, d.Remote) switch
            {
                (null, _) => ComparisonKind.OnlyRight,
                (_, null) => ComparisonKind.OnlyLeft,
                _ => Equal(d.Local.Value, d.Remote.Value) ? ComparisonKind.Same : ComparisonKind.Different,
            };
            return localIsLeft
                ? new ConfigComparisonItem(d.Key, kind, local, remote)
                : new ConfigComparisonItem(d.Key, Flip(kind), remote, local);
        });

        // DiffAsync already drops ignored keys, so the count comes from the remote side (local-only ignored keys are not counted).
        var remoteConfig = await sync.ReadRemoteConfigAsync(binding, env, ct);
        var ignored = remoteConfig.Entries.Count(e => IgnoreRules.IsIgnored(binding.Ignore, e.Key, e.Scope));
        return new([.. items.OrderBy(i => i.Key, StringComparer.Ordinal)], ignored);
    }

    private async Task<ConfigComparison> CompareEnvironmentsAsync(ProjectBinding binding, ConfigEnvironment left, ConfigEnvironment right, CompareOptions options, CancellationToken ct)
    {
        var l = await sync.ReadRemoteConfigAsync(binding, left, ct);
        var r = await sync.ReadRemoteConfigAsync(binding, right, ct);
        bool Keep(ConfigEntry e) => !IgnoreRules.IsIgnored(binding.Ignore, e.Key, e.Scope);
        var compared = EnvironmentComparer.Compare([.. l.Entries.Where(Keep)], [.. r.Entries.Where(Keep)]);
        var values = options.SecretValues ? await CompareSecretValuesAsync(compared, ct) : [];
        var items = compared.Select(i => new ConfigComparisonItem(i.Key, i.Kind, i.Left is null ? null : Show(i.Left.Value), i.Right is null ? null : Show(i.Right.Value))
        {
            SameSecret = SecretOf(i.Left) is { } a && SecretOf(i.Right) is { } b && SecretVaults.SameSecret(a, b),
            SecretValues = values.TryGetValue(i.Key, out var comparison) ? comparison : null,
        });
        var ignored = l.Entries.Concat(r.Entries).Where(e => !Keep(e)).Select(e => e.Key).Distinct(StringComparer.Ordinal).Count();
        return new([.. items], ignored);
    }

    private static Uri? SecretOf(ConfigEntry? entry) => entry is null ? null : SecretVaults.ReferencedUri(entry.Value);

    /// <summary>The value comparison of every key that is a secret on both sides; one Key Vault pass for all, one read per distinct secret.</summary>
    private async Task<Dictionary<string, SecretValueComparison>> CompareSecretValuesAsync(IReadOnlyList<ComparisonItem> items, CancellationToken ct)
    {
        var pairs = items.Where(i => SecretOf(i.Left) is not null && SecretOf(i.Right) is not null)
            .Select(i => (i.Key, Left: SecretOf(i.Left)!, Right: SecretOf(i.Right)!)).ToList();
        var result = new Dictionary<string, SecretValueComparison>(StringComparer.Ordinal);
        var toRead = pairs.Where(p => SecretVaults.VersionKey(p.Left) != SecretVaults.VersionKey(p.Right)).ToList();
        foreach (var pair in pairs.Where(p => SecretVaults.VersionKey(p.Left) == SecretVaults.VersionKey(p.Right)))
        {
            result[pair.Key] = SecretValueComparison.Same;
        }

        if (toRead.Count == 0)
        {
            return result;
        }

        var uris = toRead.SelectMany(p => new[] { p.Left, p.Right }).GroupBy(SecretVaults.VersionKey).Select(g => g.First()).ToList();
        var prints = (await FingerprintsAsync(uris, ct)).ToDictionary(p => SecretVaults.VersionKey(p.Key), p => p.Value);
        foreach (var (key, a, b) in toRead)
        {
            result[key] = prints.GetValueOrDefault(SecretVaults.VersionKey(a)) is { } x && prints.GetValueOrDefault(SecretVaults.VersionKey(b)) is { } y
                ? string.Equals(x, y, StringComparison.Ordinal) ? SecretValueComparison.Same : SecretValueComparison.Different
                : SecretValueComparison.Unreadable;
        }

        return result;
    }

    /// <summary>Every readable secret by URI; a secret that fails is left out, so only its keys are unreadable.</summary>
    private async Task<Dictionary<Uri, string>> FingerprintsAsync(IReadOnlyList<Uri> uris, CancellationToken ct)
    {
        if (fingerprints is null)
        {
            return [];
        }

        try
        {
            return new(await fingerprints.FingerprintAsync(uris, ct));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // One unreadable secret must not hide the others: try each on its own.
        }

        Dictionary<Uri, string> result = [];
        foreach (var uri in uris)
        {
            try
            {
                result[uri] = (await fingerprints.FingerprintAsync([uri], ct))[uri];
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // unreadable: no fingerprint
            }
        }

        return result;
    }

    private static ComparisonKind Flip(ComparisonKind kind) => kind switch
    {
        ComparisonKind.OnlyLeft => ComparisonKind.OnlyRight,
        ComparisonKind.OnlyRight => ComparisonKind.OnlyLeft,
        _ => kind,
    };

    private static bool Equal(StateValue a, StateValue b) => (a, b) switch
    {
        (StateValue.Plain x, StateValue.Plain y) => string.Equals(x.Value, y.Value, StringComparison.Ordinal),
        (StateValue.Secret x, StateValue.Secret y) => string.Equals(x.Fingerprint, y.Fingerprint, StringComparison.Ordinal),
        _ => false,
    };

    private static ComparisonValue Show(StateValue value) => value is StateValue.Plain p ? new(false, p.Value) : new(true, null);

    private static ComparisonValue Show(ConfigValue value) => value is ConfigValue.Plain p ? new(false, p.Value) : new(true, null);
}
