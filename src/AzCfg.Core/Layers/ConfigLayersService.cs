using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Layers;

/// <summary>
/// <see cref="IConfigLayersService"/> (ADR 0017 D6). Layers of the values target's project in .NET load order, existing files only:
/// <c>appsettings.json</c> → <c>appsettings.{Runtime}.json</c> → user-secrets (runtime <c>Development</c> only) → bound targets not
/// already listed. A bound <c>appsettings.{Name}.json</c> of another runtime environment is not loaded, so it is not a layer. Keys merge
/// case-insensitively like .NET configuration. Values from user-secrets, a separate secrets target, of keys known as Key Vault
/// references and of secret-like keys in a shared values/secrets target are fingerprints only. Azure is the active environment's
/// last-pull snapshot, a reference row that never wins.
/// </summary>
public sealed class ConfigLayersService(IEnumerable<ILocalTarget> targets, IUserStateStore state, ISecretFingerprinter fingerprinter) : IConfigLayersService
{
    private const string Development = "Development";

    public async Task<ConfigLayers> GetAsync(ProjectBinding binding, string runtimeEnvironment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeEnvironment);

        var snapshot = binding.ActiveEnvironment is null ? null : await state.LoadSnapshotAsync(binding.RepoPath, binding.ActiveEnvironment, ct);
        var azure = Azure(snapshot);
        List<ConfigLayer> layers = [];
        Dictionary<string, (string Key, List<KeyLayerValue> Values)> keys = new(StringComparer.OrdinalIgnoreCase);

        foreach (var (kind, target, secret, isBound) in Candidates(binding, runtimeEnvironment))
        {
            var local = targets.FirstOrDefault(t => t.Kind == target.Kind);
            if (local is null || !(await local.InspectAsync(target, ct)).Exists)
            {
                continue;
            }

            var index = layers.Count;
            layers.Add(new(kind, target.ResolvedFileName, isBound));
            var shared = target == binding.SecretsTarget && target == binding.ValuesTarget;
            foreach (var value in await local.ReadAsync(target, ct))
            {
                if (!keys.TryGetValue(value.Key, out var entry))
                {
                    keys[value.Key] = entry = (value.Key, []);
                }

                entry.Values.Add(new(index, Normalize(value, secret || (shared && SecretLikeKey.IsSecretLike(value.Key)), azure)));
            }
        }

        foreach (var key in azure?.Keys.Where(k => !keys.ContainsKey(k)) ?? [])
        {
            keys[key] = (azure![key].Key, []);
        }

        var result = keys.Values
            .Select(k => Key(k.Key, k.Values, AzureValue(azure, k.Key), azure is not null))
            .OrderBy(k => k.Key, StringComparer.Ordinal)
            .ToList();
        return new(runtimeEnvironment, layers, result);
    }

    /// <summary>
    /// Candidate layers in load order: the kind, the binding to read it with, whether its values are secrets and whether it is bound.
    /// A bound target named <c>appsettings.json</c> or <c>appsettings.{Runtime}.json</c> (any kind, e.g. an <c>AppSettingsLocal</c>
    /// secrets file) is that framework layer, read once through the binding with the binding's secret flag.
    /// </summary>
    private static IEnumerable<(ConfigLayerKind Kind, LocalTargetBinding Target, bool Secret, bool Bound)> Candidates(ProjectBinding binding, string runtime)
    {
        var project = binding.ValuesTarget.ProjectPath;
        LocalTargetBinding[] bound = [.. new[] { binding.ValuesTarget, binding.SecretsTarget }.Distinct()];
        List<LocalTargetBinding> framework = [];

        foreach (var (kind, file) in new[]
        {
            (ConfigLayerKind.AppSettings, (LocalTargetBinding?)new(LocalTargetKind.AppSettings, project, LocalFileFormat.NestedJson)),
            (ConfigLayerKind.AppSettingsEnvironment, EnvironmentFile(project, runtime)),
        })
        {
            if (file is null)
            {
                continue;
            }

            if (bound.FirstOrDefault(b => SameFile(b, file)) is { } match)
            {
                framework.Add(match);
                yield return (kind, match, IsSecret(binding, match), true);
            }
            else
            {
                yield return (kind, file, false, false);
            }
        }

        if (runtime.Equals(Development, StringComparison.OrdinalIgnoreCase))
        {
            var userSecrets = binding.SecretsTarget.Kind == LocalTargetKind.UserSecrets
                ? binding.SecretsTarget
                : new LocalTargetBinding(LocalTargetKind.UserSecrets, project, LocalFileFormat.NestedJson);
            yield return (ConfigLayerKind.UserSecrets, userSecrets, true, bound.Contains(userSecrets));
        }

        // User-secrets and appsettings*.json load only as the framework layers above (or not at all for this runtime).
        foreach (var target in bound.Where(b => !framework.Contains(b) && b.Kind is not (LocalTargetKind.UserSecrets or LocalTargetKind.AppSettings)))
        {
            yield return (ConfigLayerKind.LocalTarget, target, IsSecret(binding, target), true);
        }
    }

    private static bool IsSecret(ProjectBinding binding, LocalTargetBinding target) => target == binding.SecretsTarget && target != binding.ValuesTarget;

    /// <summary><c>appsettings.{Runtime}.json</c>, or <c>null</c> when the runtime name cannot form such a file name.</summary>
    private static LocalTargetBinding? EnvironmentFile(string project, string runtime)
    {
        try
        {
            return new(LocalTargetKind.AppSettings, project, LocalFileFormat.NestedJson, $"appsettings.{runtime}.json");
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The same file next to the same project, whatever the target kind (file names compare case-insensitively).</summary>
    private static bool SameFile(LocalTargetBinding a, LocalTargetBinding b) =>
        a.Kind != LocalTargetKind.UserSecrets
        && b.Kind != LocalTargetKind.UserSecrets
        && string.Equals(a.ResolvedFileName, b.ResolvedFileName, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.ProjectPath, b.ProjectPath, StringComparison.Ordinal);

    /// <summary>The snapshot keyed case-insensitively (first key wins on a case-only duplicate); <c>null</c> without a snapshot.</summary>
    private static Dictionary<string, (string Key, StateValue Value)>? Azure(ConfigState? snapshot)
    {
        if (snapshot is null)
        {
            return null;
        }

        Dictionary<string, (string Key, StateValue Value)> azure = new(StringComparer.OrdinalIgnoreCase);
        foreach (var item in snapshot.Items.Values.OrderBy(i => i.Key, StringComparer.Ordinal))
        {
            azure.TryAdd(item.Key, (item.Key, item.Value));
        }

        return azure;
    }

    private static StateValue? AzureValue(Dictionary<string, (string Key, StateValue Value)>? azure, string key) =>
        azure is not null && azure.TryGetValue(key, out var item) ? item.Value : null;

    private StateValue Normalize(LocalValue value, bool secret, Dictionary<string, (string Key, StateValue Value)>? azure)
    {
        var known = AzureValue(azure, value.Key) as StateValue.Secret;
        return secret || known is not null
            ? new StateValue.Secret(known?.SecretUri, fingerprinter.Fingerprint(new SecretString(value.Value)))
            : new StateValue.Plain(value.Value);
    }

    private KeyLayers Key(string key, List<KeyLayerValue> values, StateValue? azure, bool hasSnapshot)
    {
        var winner = values.Count == 0 ? null : values[^1];
        var relation = !hasSnapshot ? AzureRelation.Unknown
            : winner is null ? AzureRelation.MissingLocally
            : azure is null ? AzureRelation.MissingInAzure
            : Same(winner.Value, azure) ? AzureRelation.Same
            : AzureRelation.Differs;
        return new(key, values, winner?.LayerIndex, azure, relation);
    }

    private bool Same(StateValue local, StateValue azure) => (local, azure) switch
    {
        (StateValue.Plain l, StateValue.Plain a) => string.Equals(l.Value, a.Value, StringComparison.Ordinal),
        (StateValue.Secret l, StateValue.Secret a) => string.Equals(l.Fingerprint, a.Fingerprint, StringComparison.Ordinal),
        (StateValue.Secret l, StateValue.Plain a) => string.Equals(l.Fingerprint, fingerprinter.Fingerprint(new SecretString(a.Value)), StringComparison.Ordinal),
        (StateValue.Plain l, StateValue.Secret a) => string.Equals(fingerprinter.Fingerprint(new SecretString(l.Value)), a.Fingerprint, StringComparison.Ordinal),
        _ => false,
    };
}
