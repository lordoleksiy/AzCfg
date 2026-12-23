using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;

namespace AzCfg.Core.Tests.Fakes;

internal sealed class FakeSecretStore(Dictionary<Uri, string> values, List<string>? calls = null) : ISecretStore
{
    public List<(Uri Vault, string Name, string Value)> Sets { get; } = [];
    public List<Uri> ExistsCalls { get; } = [];
    public List<Uri> Reads { get; } = [];
    public HashSet<Uri> ExistsThrows { get; } = [];
    public HashSet<Uri> Missing { get; } = [];

    /// <summary>URIs that exist even when <see cref="ExistsByDefault"/> is <c>false</c>.</summary>
    public HashSet<Uri> Existing { get; } = [];

    /// <summary>Secrets that exist but are disabled: <see cref="ExistsAsync"/> says <c>false</c>, <see cref="GetPresenceAsync"/> says <see cref="SecretPresence.Disabled"/>.</summary>
    public HashSet<Uri> Disabled { get; } = [];

    /// <summary>What <see cref="ExistsAsync"/> answers for a URI that is neither in <see cref="Missing"/> nor throws.</summary>
    public bool ExistsByDefault { get; set; } = true;

    public List<Uri> ListCalls { get; } = [];
    public List<SecretNameInfo> Names { get; } = [];
    public bool ListThrows { get; set; }

    public Task<IReadOnlyList<SecretNameInfo>> ListNamesAsync(Uri vaultUri, CancellationToken ct)
    {
        ListCalls.Add(vaultUri);
        return ListThrows
            ? throw new UnauthorizedAccessException("no access, value=CANARY")
            : Task.FromResult<IReadOnlyList<SecretNameInfo>>([.. Names]);
    }

    public Task<string> GetAsync(Uri secretUri, CancellationToken ct)
    {
        Reads.Add(secretUri);
        return Task.FromResult(values[secretUri]);
    }

    public Task<Uri> SetAsync(Uri vaultUri, string name, string value, CancellationToken ct)
    {
        calls?.Add($"secret:{name}");
        Sets.Add((vaultUri, name, value));
        return Task.FromResult(new Uri($"{vaultUri.AbsoluteUri}secrets/{name}/v2"));
    }

    public Task<bool> ExistsAsync(Uri secretUri, CancellationToken ct)
    {
        ExistsCalls.Add(secretUri);
        return ExistsThrows.Contains(secretUri)
            ? throw new UnauthorizedAccessException("no access, value=CANARY")
            : Task.FromResult((ExistsByDefault || Existing.Contains(secretUri)) && !Missing.Contains(secretUri) && !Disabled.Contains(secretUri));
    }

    public async Task<SecretPresence> GetPresenceAsync(Uri secretUri, CancellationToken ct) =>
        await ExistsAsync(secretUri, ct) ? SecretPresence.Enabled : Disabled.Contains(secretUri) ? SecretPresence.Disabled : SecretPresence.Missing;
}
