using AzCfg.Core.Abstractions;
using AzCfg.Core.Layers;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Ui.Demo;

/// <summary>
/// The demo's <see cref="IConfigLayersService"/> (ADR 0017 D6) over the sample folder and the in-memory state, so the inspector's
/// Layers section has realistic data before Core's service lands: <c>appsettings.json</c> → <c>appsettings.{Runtime}.json</c> →
/// user-secrets (Development only, when bound) → the other bound targets, read through the registered <see cref="ILocalTarget"/>s;
/// the Azure reference is the active environment's last-pull snapshot. Values from user-secrets, a separate secrets target or of
/// keys the snapshot knows as Key Vault references are <see cref="StateValue.Secret"/> (fingerprint only).
/// </summary>
public sealed class DemoConfigLayersService(IEnumerable<ILocalTarget> targets, IUserStateStore state, ISecretFingerprinter fingerprinter) : IConfigLayersService
{
    private const string Development = "Development";

    public async Task<ConfigLayers> GetAsync(ProjectBinding binding, string runtimeEnvironment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeEnvironment);

        var csproj = binding.ValuesTarget.ProjectPath;
        var folder = Path.GetDirectoryName(csproj) ?? ".";
        var sources = new List<(ConfigLayer Layer, LocalTargetBinding Target)>();
        AddFile(sources, binding, folder, csproj, "appsettings.json", ConfigLayerKind.AppSettings);
        AddFile(sources, binding, folder, csproj, $"appsettings.{runtimeEnvironment}.json", ConfigLayerKind.AppSettingsEnvironment);
        if (string.Equals(runtimeEnvironment, Development, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var target in Bound(binding).Where(t => t.Kind == LocalTargetKind.UserSecrets))
            {
                sources.Add((new ConfigLayer(ConfigLayerKind.UserSecrets, target.ResolvedFileName, true), target));
            }
        }

        foreach (var target in Bound(binding).Where(t => t.Kind != LocalTargetKind.UserSecrets))
        {
            if (!sources.Any(s => s.Layer.FileName.Equals(target.ResolvedFileName, StringComparison.OrdinalIgnoreCase)))
            {
                sources.Add((new ConfigLayer(ConfigLayerKind.LocalTarget, target.ResolvedFileName, true), target));
            }
        }

        var snapshot = binding.ActiveEnvironment is { } active ? await state.LoadSnapshotAsync(binding.RepoPath, active, ct) : null;
        var values = new SortedDictionary<string, List<KeyLayerValue>>(StringComparer.Ordinal);
        for (var i = 0; i < sources.Count; i++)
        {
            var (layer, target) = sources[i];
            var secretLayer = layer.Kind == ConfigLayerKind.UserSecrets
                || (target == binding.SecretsTarget && binding.SecretsTarget != binding.ValuesTarget);
            foreach (var value in await targets.First(t => t.Kind == target.Kind).ReadAsync(target, ct))
            {
                var secret = secretLayer || snapshot?.Items.GetValueOrDefault(value.Key)?.Value is StateValue.Secret;
                StateValue stateValue = secret
                    ? new StateValue.Secret(null, fingerprinter.Fingerprint(new SecretString(value.Value)))
                    : new StateValue.Plain(value.Value);
                (values.TryGetValue(value.Key, out var list) ? list : values[value.Key] = []).Add(new KeyLayerValue(i, stateValue));
            }
        }

        foreach (var key in snapshot?.Items.Keys ?? [])
        {
            values.TryAdd(key, []);
        }

        var keys = values.Select(kv => KeyOf(kv.Key, kv.Value, snapshot)).ToList();
        return new ConfigLayers(runtimeEnvironment, [.. sources.Select(s => s.Layer)], keys);
    }

    private static IEnumerable<LocalTargetBinding> Bound(ProjectBinding binding) =>
        binding.ValuesTarget == binding.SecretsTarget ? [binding.ValuesTarget] : [binding.ValuesTarget, binding.SecretsTarget];

    /// <summary>Adds an existing <c>appsettings*.json</c> of the project folder (its real name), read as an <c>AppSettings</c> file.</summary>
    private static void AddFile(List<(ConfigLayer, LocalTargetBinding)> sources, ProjectBinding binding, string folder, string csproj, string fileName, ConfigLayerKind kind)
    {
        var existing = Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.json").Select(Path.GetFileName).FirstOrDefault(f => string.Equals(f, fileName, StringComparison.OrdinalIgnoreCase))
            : null;
        if (existing is null || existing.Equals("appsettings.local.json", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var target = new LocalTargetBinding(LocalTargetKind.AppSettings, csproj, LocalFileFormat.NestedJson, existing);
        var bound = Bound(binding).Any(t => t.Kind == LocalTargetKind.AppSettings && t.ResolvedFileName.Equals(existing, StringComparison.OrdinalIgnoreCase));
        sources.Add((new ConfigLayer(kind, existing, bound), target));
    }

    private static KeyLayers KeyOf(string key, List<KeyLayerValue> values, ConfigState? snapshot)
    {
        int? winner = values.Count > 0 ? values[^1].LayerIndex : null;
        var azure = snapshot?.Items.GetValueOrDefault(key)?.Value;
        var local = values.Count > 0 ? values[^1].Value : null;
        var relation = snapshot is null ? AzureRelation.Unknown
            : azure is null ? AzureRelation.MissingInAzure
            : local is null ? AzureRelation.MissingLocally
            : Same(local, azure) ? AzureRelation.Same
            : AzureRelation.Differs;
        return new KeyLayers(key, values, winner, azure, relation);
    }

    private static bool Same(StateValue local, StateValue azure) => (local, azure) switch
    {
        (StateValue.Plain l, StateValue.Plain a) => l.Value == a.Value,
        (StateValue.Secret l, StateValue.Secret a) => l.Fingerprint == a.Fingerprint,
        _ => false,
    };
}
