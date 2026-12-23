using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;

namespace AzCfg.Infrastructure.InMemory;

/// <summary>
/// In-memory Key Vault: secrets keyed by <c>(vault, name)</c>. <see cref="GetAsync"/> accepts versioned and versionless
/// secret identifiers; <see cref="SetAsync"/> returns a versioned identifier like Key Vault does (and enables the secret again,
/// as a new version does). Every write stamps the secret with <see cref="SecretNameInfo.UpdatedOn"/>: whole seconds that grow with every
/// write, so a second write is always later, as in Key Vault, whatever the clock says. <see cref="Disable"/> marks a secret disabled: it exists, but <see cref="ExistsAsync"/> says <c>false</c>.
/// </summary>
public sealed class InMemorySecretStore(TimeProvider? time = null) : ISecretStore
{
    private readonly Dictionary<(string Vault, string Name), string> _secrets = [];
    private readonly HashSet<(string Vault, string Name)> _disabled = [];
    private readonly Dictionary<(string Vault, string Name), DateTimeOffset> _updated = [];
    private int _versions;
    private DateTimeOffset _last = DateTimeOffset.MinValue;

    /// <summary>Seeds a secret and returns its versionless identifier (what an App Configuration reference holds).</summary>
    public Uri Add(string vault, string name, string value)
    {
        var vaultUri = new Uri(vault);
        _secrets[(Authority(vaultUri), name)] = value;
        Stamp((Authority(vaultUri), name));
        return new Uri($"{Authority(vaultUri)}/secrets/{name}");
    }

    public string? Value(Uri secretUri) => _secrets.GetValueOrDefault(Parse(secretUri));

    public Task<string> GetAsync(Uri secretUri, CancellationToken ct) =>
        Task.FromResult(_secrets.TryGetValue(Parse(secretUri), out var value) ? value : throw new InvalidOperationException($"Secret '{secretUri}' not found."));

    public Task<Uri> SetAsync(Uri vaultUri, string name, string value, CancellationToken ct)
    {
        _secrets[(Authority(vaultUri), name)] = value;
        Stamp((Authority(vaultUri), name));
        _disabled.Remove((Authority(vaultUri), name));
        return Task.FromResult(new Uri($"{Authority(vaultUri)}/secrets/{name}/v{++_versions}"));
    }

    /// <summary>Deletes a secret (versioned or versionless identifier), as if it was removed from the vault.</summary>
    public bool Remove(Uri secretUri) => _disabled.Remove(Parse(secretUri)) | _updated.Remove(Parse(secretUri)) | _secrets.Remove(Parse(secretUri));

    /// <summary>Marks an existing secret disabled (versioned or versionless identifier).</summary>
    public void Disable(Uri secretUri)
    {
        var key = Parse(secretUri);
        if (_secrets.ContainsKey(key))
        {
            _disabled.Add(key);
        }
    }

    public async Task<bool> ExistsAsync(Uri secretUri, CancellationToken ct) => await GetPresenceAsync(secretUri, ct) == SecretPresence.Enabled;

    public Task<SecretPresence> GetPresenceAsync(Uri secretUri, CancellationToken ct)
    {
        var key = Parse(secretUri);
        return Task.FromResult(!_secrets.ContainsKey(key) ? SecretPresence.Missing : _disabled.Contains(key) ? SecretPresence.Disabled : SecretPresence.Enabled);
    }

    public Task<IReadOnlyList<SecretNameInfo>> ListNamesAsync(Uri vaultUri, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<SecretNameInfo>>([.. _secrets.Keys.Where(k => k.Vault == Authority(vaultUri)).Select(k => new SecretNameInfo(k.Name, !_disabled.Contains(k)) { UpdatedOn = _updated.GetValueOrDefault(k) }).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase)]);

    private void Stamp((string Vault, string Name) key)
    {
        var now = (time ?? TimeProvider.System).GetUtcNow();
        var seconds = new DateTimeOffset(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
        _last = seconds > _last ? seconds : _last.AddSeconds(1);
        _updated[key] = _last;
    }

    private static (string Vault, string Name) Parse(Uri secretUri) =>
        (Authority(secretUri), secretUri.Segments.SkipWhile(s => s != "secrets/").Skip(1).First().TrimEnd('/'));

    private static string Authority(Uri uri) => uri.GetLeftPart(UriPartial.Authority);
}
