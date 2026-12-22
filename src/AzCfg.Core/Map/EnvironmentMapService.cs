using AzCfg.Core.Abstractions;
using AzCfg.Core.Health;
using AzCfg.Core.Layers;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.UseCases;

namespace AzCfg.Core.Map;

/// <summary><see cref="IEnvironmentMapService"/> (ADR 0023): reads every store once in parallel, the bound projects' local layers and, on request, the vaults' secret names.</summary>
public sealed class EnvironmentMapService(
    IConfigStore store,
    ISecretStore secrets,
    IUserStateStore state,
    IConfigLayersService layers,
    IEnumerable<IRemoteConfigProvider> providers,
    IAccessErrorClassifier errors) : IEnvironmentMapService
{
    /// <summary>The local column shows what the project's files give a developer's run.</summary>
    private const string Runtime = "Development";

    public async Task<EnvironmentMap> GetAsync(IReadOnlyList<ConfigEnvironment> environments, EnvironmentMapOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(environments);
        ArgumentNullException.ThrowIfNull(options);

        var reads = await Task.WhenAll(environments.Select(e => ReadStoreAsync(e, ct)));
        var bindings = await BindingLookup.ListAsync(state, ct);
        var wanted = reads.SelectMany(r => r.Entries).Select(e => e.Service).OfType<string>()
            .Where(s => options.Services?.Contains(s, StringComparer.OrdinalIgnoreCase) ?? true)
            .ToHashSet(StringComparer.Ordinal);

        Dictionary<string, LocalServiceValues> locals = new(StringComparer.Ordinal);
        foreach (var group in bindings.Where(b => wanted.Contains(b.Service)).GroupBy(b => b.Service, StringComparer.Ordinal))
        {
            locals[group.Key] = await ReadLocalAsync([.. group], ct);
        }

        var map = EnvironmentMapBuilder.Build(reads, locals, options.Services);
        return options.Secrets ? map with { Secrets = await SecretsAsync(reads, bindings, ct) } : map;
    }

    private async Task<StoreRead> ReadStoreAsync(ConfigEnvironment env, CancellationToken ct)
    {
        try
        {
            List<StoreEntry> entries = [];
            await foreach (var entry in store.ReadAllAsync(env, ct))
            {
                entries.Add(entry);
            }

            return new(env, entries);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            return new(env, [], errors.Classify(e));
        }
    }

    private async Task<LocalServiceValues> ReadLocalAsync(IReadOnlyList<ProjectBinding> bindings, CancellationToken ct)
    {
        LocalServiceValues? unreadable = null;
        foreach (var binding in bindings)
        {
            try
            {
                var read = await layers.GetAsync(binding, Runtime, ct);
                if (read.Layers.Count > 0)
                {
                    return new(Project(binding), read, binding.Ignore);
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // A broken local file must not hide the environments; the cells say "unavailable".
                unreadable ??= new(Project(binding), null, binding.Ignore, Unreadable: true);
            }
        }

        return unreadable ?? new(Project(bindings[0]), null, bindings[0].Ignore);
    }

    private static MapProject Project(ProjectBinding binding) => new(binding.RepoPath, binding.ValuesTarget.ProjectPath);

    private async Task<MapSecrets> SecretsAsync(IReadOnlyList<StoreRead> reads, IReadOnlyList<ProjectBinding> bindings, CancellationToken ct)
    {
        List<string> unread = [.. reads.Where(r => r.Failure is not null).Select(r => r.Environment.Name)];
        List<Uri> references = [.. reads.SelectMany(r => r.Entries).Select(e => (e.Entry.Value as ConfigValue.KeyVaultRef)?.SecretUri).OfType<Uri>()];

        var apps = bindings.SelectMany(b => (b.Remotes ?? []).SelectMany(r => r.LocationByEnvironment.Select(l => (
            Name: $"{b.Service}: {l.Key}@{r.Name}", Location: l.Value)))).DistinctBy(a => a.Location);
        foreach (var (name, location) in apps)
        {
            try
            {
                var provider = providers.FirstOrDefault(p => p.Kind == location.Kind) ?? throw new NotSupportedException();
                await foreach (var uri in provider.ReadSecretReferencesAsync(location, ct))
                {
                    references.Add(uri);
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                unread.Add(name);
            }
        }

        references.RemoveAll(u => KeyMapper.TrySecretNameOf(u) is null);
        var referenced = references.Select(u => (Vault(u), KeyMapper.SecretNameOf(u).ToUpperInvariant())).ToHashSet();
        var vaults = references.Select(Vault).Concat(bindings.SelectMany(b => b.VaultByEnvironment.Values).Select(Vault))
            .Distinct().OrderBy(v => v.AbsoluteUri, StringComparer.Ordinal);
        return new(await Task.WhenAll(vaults.Select(v => ReadVaultAsync(v, referenced, ct))), unread);
    }

    private async Task<MapVault> ReadVaultAsync(Uri vault, HashSet<(Uri Vault, string Name)> referenced, CancellationToken ct)
    {
        try
        {
            var names = await secrets.ListNamesAsync(vault, ct);
            return new(vault, EnvironmentAccess.Ok, null, names.Count, [.. names.Where(n => !referenced.Contains((vault, n.Name.ToUpperInvariant())))]);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            var failure = errors.Classify(e);
            return new(vault, failure.Access, failure.Reason, 0, []);
        }
    }

    private static Uri Vault(Uri uri) => new(uri.GetLeftPart(UriPartial.Authority));
}
