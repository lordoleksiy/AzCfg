using AzCfg.Core.Abstractions;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Plans;

/// <summary>
/// The target environment of a plan as it is now: its settings after label selection (read once) and one listing per vault, made on demand
/// (ADR 0024 D3). A listing that fails (not by cancellation) makes every secret of that vault unknown. Never reads a secret value.
/// </summary>
internal sealed class PlanTarget
{
    private readonly ISecretStore _secrets;
    private readonly Dictionary<ScopedKey, ConfigEntry> _byId;
    private readonly Dictionary<string, Dictionary<string, SecretNameInfo>?> _listings = new(StringComparer.OrdinalIgnoreCase);

    private PlanTarget(ISecretStore secrets, ProjectBinding binding, ConfigEnvironment env, IReadOnlyList<ConfigEntry> entries, IReadOnlyList<SyncWarning> warnings)
    {
        _secrets = secrets;
        Binding = binding;
        Env = env;
        Entries = entries;
        ReadWarnings = warnings;
        _byId = entries.ToDictionary(e => new ScopedKey(e.Scope, e.Key));
        ReferencedHosts = entries.Select(e => SecretVaults.ReferencedUri(e.Value)).OfType<Uri>().Select(u => u.Host).ToHashSet(StringComparer.OrdinalIgnoreCase);
        BoundVault = binding.VaultByEnvironment.GetValueOrDefault(env.Name) is { } bound ? SecretVaults.Vault(bound) : null;
    }

    public ProjectBinding Binding { get; }

    public ConfigEnvironment Env { get; }

    /// <summary>One copy per scope and key (ADR 0008).</summary>
    public IReadOnlyList<ConfigEntry> Entries { get; }

    public IReadOnlyList<SyncWarning> ReadWarnings { get; }

    /// <summary>Hosts of every vault that a setting of the environment references.</summary>
    public IReadOnlySet<string> ReferencedHosts { get; }

    public Uri? BoundVault { get; }

    /// <summary>Loads <paramref name="env"/>; throws <see cref="InvalidOperationException"/> for a remote (App Service / Function App).</summary>
    public static async Task<PlanTarget> LoadAsync(IConfigStore store, ISecretStore secrets, ProjectBinding binding, ConfigEnvironment env, CancellationToken ct)
    {
        EnsureNotRemote(env);
        var (entries, warnings) = LabelSelector.Select(await store.ReadAsync(env, binding.Service, ct).ToListAsync(ct), env);
        return new(secrets, binding, env, entries, warnings);
    }

    public static void EnsureNotRemote(ConfigEnvironment env)
    {
        if (env.Remote is not null)
        {
            throw new InvalidOperationException($"Environment '{env.DisplayName}' is an App Service / Function App remote; plan files do not support remotes.");
        }
    }

    /// <summary>The copy a read sees; in label mode it may live under another label (<see cref="IsWritable"/>).</summary>
    public ConfigEntry? Copy(ScopedKey id) => _byId.GetValueOrDefault(id);

    /// <summary>Whether a write may change <paramref name="entry"/> itself; in label mode only the environment's own label (as <c>ThreeWayDiff</c>).</summary>
    public bool IsWritable(ConfigEntry entry) => Env.Label is null || entry.Label == Env.Label;

    /// <summary>The vault of a new secret of the key: its own reference, else the bound vault, else the most used one (as <c>push</c>).</summary>
    public Uri? ResolvedVault(ScopedKey id) =>
        Copy(id) is { } copy && SecretVaults.ReferencedUri(copy.Value) is { } own
            ? SecretVaults.Vault(own)
            : BoundVault ?? SecretVaults.MostFrequentVault(Entries, ConfigScope.Service) ?? SecretVaults.MostFrequentVault(Entries, ConfigScope.Global);

    /// <summary>The state of <paramref name="name"/> in <paramref name="vault"/>; the vault is listed once per target.</summary>
    public async Task<SecretState> StateAsync(Uri vault, string name, CancellationToken ct)
    {
        if (!_listings.TryGetValue(vault.Host, out var listing))
        {
            try
            {
                listing = (await _secrets.ListNamesAsync(SecretVaults.Vault(vault), ct)).ToDictionary(n => n.Name, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                listing = null;
            }

            _listings[vault.Host] = listing;
        }

        return listing is null
            ? SecretState.Unknown
            : listing.TryGetValue(name, out var info) ? new(true, info.Enabled, Truncate(info.UpdatedOn)) : new(false, false, null);
    }

    /// <summary><c>UpdatedOn</c> has a resolution of one second (ADR 0024 D4).</summary>
    public static DateTimeOffset? Truncate(DateTimeOffset? value) =>
        value is { } v ? new DateTimeOffset(v.UtcTicks - (v.UtcTicks % TimeSpan.TicksPerSecond), TimeSpan.Zero) : null;
}
