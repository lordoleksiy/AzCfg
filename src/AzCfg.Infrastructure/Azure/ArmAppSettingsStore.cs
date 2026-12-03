using System.Security.Cryptography;
using System.Text;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Sync;
using Azure;
using Azure.ResourceManager;

namespace AzCfg.Infrastructure.Azure;

/// <summary>
/// <see cref="IAppSettingsStore"/> over ARM (Web App, Function App, deployment slots). ARM does not expose an ETag for the
/// application settings of a site, so the ETag is a stable content hash (<c>sha256:</c> + hex of the settings sorted by
/// name, ordinal). <see cref="ReplaceAsync"/> re-reads the settings and compares the hash with <c>expectedETag</c> before
/// writing (optimistic check; ARM has no atomic compare-and-set, a concurrent write in that window is not detected).
/// A mismatch, or an ARM 412, returns <c>ApplyResult(0, keys)</c>; a <c>null</c> <c>expectedETag</c> writes unconditionally.
/// Other errors (401/403/404/network) propagate for <see cref="AzureErrors"/>. Needs <c>Microsoft.Web/sites/config/list/action</c>
/// (read) and <c>Microsoft.Web/sites/config/write</c> (Website Contributor).
/// </summary>
internal sealed class ArmAppSettingsStore(IArmAppSettingsClient client) : IAppSettingsStore
{
    public ArmAppSettingsStore(ArmClient arm)
        : this(new ArmAppSettingsClient(arm))
    {
    }

    public async Task<AppSettingsSnapshot> ReadAsync(string resourceId, string? slot, CancellationToken ct)
    {
        var settings = await client.ListAsync(resourceId, slot, ct);
        return new AppSettingsSnapshot(settings, ComputeETag(settings));
    }

    public async Task<ApplyResult> ReplaceAsync(string resourceId, string? slot, IReadOnlyDictionary<string, string> settings, string? expectedETag, CancellationToken ct)
    {
        if (expectedETag is not null)
        {
            var current = await client.ListAsync(resourceId, slot, ct);
            if (ComputeETag(current) != expectedETag)
            {
                return new ApplyResult(0, [.. settings.Keys]);
            }
        }

        try
        {
            await client.UpdateAsync(resourceId, slot, settings, ct);
        }
        catch (RequestFailedException ex) when (ex.Status == 412)
        {
            return new ApplyResult(0, [.. settings.Keys]);
        }

        return new ApplyResult(settings.Count, []);
    }

    internal static string ComputeETag(IReadOnlyDictionary<string, string> settings)
    {
        var text = new StringBuilder();
        foreach (var (key, value) in settings.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            text.Append(key).Append('\0').Append(value).Append('\n');
        }

        return "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
