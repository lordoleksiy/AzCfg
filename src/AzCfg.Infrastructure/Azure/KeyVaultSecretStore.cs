using System.Collections.Concurrent;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using Azure;
using Azure.Security.KeyVault.Secrets;

namespace AzCfg.Infrastructure.Azure;

/// <summary>
/// Reads and writes Key Vault secrets, keeping one <see cref="SecretClient"/> per vault.
/// <see cref="GetAsync"/> and <see cref="ExistsAsync"/> throw <see cref="ArgumentException"/> if the URI is not a secret identifier.
/// </summary>
public sealed class KeyVaultSecretStore(Func<Uri, SecretClient> clientFactory) : ISecretStore
{
    private readonly ConcurrentDictionary<Uri, SecretClient> _clients = new();

    public async Task<string> GetAsync(Uri secretUri, CancellationToken ct)
    {
        var id = new KeyVaultSecretIdentifier(secretUri);
        return (await Client(id.VaultUri).GetSecretAsync(id.Name, id.Version, ct)).Value.Value;
    }

    public async Task<Uri> SetAsync(Uri vaultUri, string name, string value, CancellationToken ct) =>
        (await Client(vaultUri).SetSecretAsync(name, value, ct)).Value.Id;

    /// <summary>
    /// <see cref="SecretPresence.Enabled"/> only; a disabled or missing secret is <c>false</c> (see <see cref="GetPresenceAsync"/>).
    /// </summary>
    public async Task<bool> ExistsAsync(Uri secretUri, CancellationToken ct) => await GetPresenceAsync(secretUri, ct) == SecretPresence.Enabled;

    /// <summary>
    /// Lists the secret's version <em>properties</em> (never a value). A versioned identifier is judged by that version (missing when it is
    /// not listed); a versionless one by its newest version (by creation time, all pages). A 404 means the secret does not exist.
    /// </summary>
    public async Task<SecretPresence> GetPresenceAsync(Uri secretUri, CancellationToken ct)
    {
        var id = new KeyVaultSecretIdentifier(secretUri);
        try
        {
            SecretProperties? newest = null;
            await foreach (var properties in Client(id.VaultUri).GetPropertiesOfSecretVersionsAsync(id.Name, ct))
            {
                if (id.Version is not null)
                {
                    if (string.Equals(properties.Version, id.Version, StringComparison.OrdinalIgnoreCase))
                    {
                        return Presence(properties);
                    }
                }
                else if (newest is null || (properties.CreatedOn ?? DateTimeOffset.MinValue) > (newest.CreatedOn ?? DateTimeOffset.MinValue))
                {
                    newest = properties;
                }
            }

            return newest is null ? SecretPresence.Missing : Presence(newest);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return SecretPresence.Missing;
        }
    }

    private static SecretPresence Presence(SecretProperties properties) => properties.Enabled == false ? SecretPresence.Disabled : SecretPresence.Enabled;

    /// <summary>Lists secret <em>properties</em> only (<c>GetPropertiesOfSecretsAsync</c>, every page): the name and the enabled flag, never a value.</summary>
    public async Task<IReadOnlyList<SecretNameInfo>> ListNamesAsync(Uri vaultUri, CancellationToken ct)
    {
        List<SecretNameInfo> names = [];
        await foreach (var properties in Client(vaultUri).GetPropertiesOfSecretsAsync(ct))
        {
            names.Add(new(properties.Name, properties.Enabled != false) { UpdatedOn = properties.UpdatedOn });
        }

        return [.. names.OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private SecretClient Client(Uri vaultUri) => _clients.GetOrAdd(vaultUri, clientFactory);
}
