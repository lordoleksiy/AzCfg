using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Remotes;

/// <summary>
/// <see cref="IRemoteConfigProvider"/> over the App Settings of an App Service / Function App (ADR 0014, amendment 2, rule 3):
/// <c>A__B</c> and <c>A:B</c> read as <c>A:B</c> (writes use <c>__</c>), <c>@Microsoft.KeyVault(...)</c> reads as
/// <see cref="ConfigValue.KeyVaultRef"/>, every entry is <see cref="ConfigScope.Service"/> without label or ETag.
/// Platform keys (<see cref="PlatformIgnore"/>) and the caller's <c>keep</c> patterns are never read and are preserved
/// untouched on writes. The <c>keep</c> patterns reach the provider through the additive overloads of
/// <see cref="IRemoteConfigProvider"/> (the forms without it use no patterns).
/// Apply (rule 4): re-reads, checks every change's <see cref="Change.Before"/> still holds, then replaces the whole dictionary
/// with the read ETag; if any key conflicts nothing is written and those keys are returned in <see cref="ApplyResult.Failed"/>;
/// a stale ETag returns every planned key. Keys are reported as <c>A:B</c>, without a scope prefix.
/// </summary>
public sealed partial class AppServiceSettingsProvider(IAppSettingsStore store) : IRemoteConfigProvider
{
    private const string RefPrefix = "@Microsoft.KeyVault(";

    public RemoteKind Kind => RemoteKind.AppServiceSettings;

    public RemoteCapabilities Capabilities => RemoteCapabilities.Delete | RemoteCapabilities.KeyVaultReferences | RemoteCapabilities.RestartsOnWrite;

    public IReadOnlyList<string> PlatformIgnore { get; } = ["WEBSITE_*", "FUNCTIONS_*", "AzureWebJobs*", "APPLICATIONINSIGHTS_*", "APPINSIGHTS_*", "SCM_*"];

    public IAsyncEnumerable<ConfigEntry> ReadAsync(RemoteLocation location, string service, CancellationToken ct) => ReadAsync(location, service, null, ct);

    public async IAsyncEnumerable<ConfigEntry> ReadAsync(RemoteLocation location, string service, IReadOnlyList<string>? keep, [EnumeratorCancellation] CancellationToken ct)
    {
        var snapshot = await store.ReadAsync(location.Address, location.Slot, ct);
        foreach (var (name, value) in snapshot.Settings)
        {
            var key = Canonical(name);
            if (!IsHidden(name, key, keep))
            {
                yield return new ConfigEntry(key, ConfigScope.Service, ParseValue(value));
            }
        }
    }

    public async IAsyncEnumerable<Uri> ReadSecretReferencesAsync(RemoteLocation location, [EnumeratorCancellation] CancellationToken ct)
    {
        var snapshot = await store.ReadAsync(location.Address, location.Slot, ct);
        foreach (var value in snapshot.Settings.Values)
        {
            if (ParseValue(value) is ConfigValue.KeyVaultRef reference)
            {
                yield return reference.SecretUri;
            }
        }
    }

    public Task<ApplyResult> ApplyAsync(RemoteLocation location, string service, IReadOnlyList<Change> changes, CancellationToken ct) =>
        ApplyAsync(location, service, changes, null, ct);

    public async Task<ApplyResult> ApplyAsync(RemoteLocation location, string service, IReadOnlyList<Change> changes, IReadOnlyList<string>? keep, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var snapshot = await store.ReadAsync(location.Address, location.Slot, ct);
        var settings = new Dictionary<string, string>(snapshot.Settings, StringComparer.OrdinalIgnoreCase);
        var current = new Dictionary<string, (string Name, ConfigValue Value)>(StringComparer.Ordinal);
        foreach (var (name, value) in snapshot.Settings)
        {
            var key = Canonical(name);
            if (!IsHidden(name, key, keep))
            {
                current[key] = (name, ParseValue(value));
            }
        }

        List<string> failed = [];
        foreach (var change in changes)
        {
            var key = (change.After ?? change.Before)!.Key;
            var found = current.TryGetValue(key, out var existing);
            var holds = change.Before is null ? !found : found && existing.Value == change.Before.Value;
            if (!holds || change.Kind == ChangeKind.CreateSecret)
            {
                failed.Add(key);
            }
        }

        if (failed.Count > 0)
        {
            return new ApplyResult(0, failed);
        }

        foreach (var change in changes)
        {
            var key = (change.After ?? change.Before)!.Key;
            if (current.TryGetValue(key, out var existing))
            {
                settings.Remove(existing.Name);
            }

            if (change.After is { } after)
            {
                settings[key.Replace(":", "__", StringComparison.Ordinal)] = FormatValue(after.Value, key);
            }
        }

        var result = await store.ReplaceAsync(location.Address, location.Slot, settings, snapshot.ETag, ct);
        // The store reports every raw name of the app; only the planned keys are the caller's business.
        return result.Failed.Count > 0 ? new ApplyResult(0, [.. changes.Select(c => (c.After ?? c.Before)!.Key)]) : new ApplyResult(changes.Count, []);
    }

    private bool IsHidden(string rawName, string key, IReadOnlyList<string>? keep) =>
        IgnoreRules.IsIgnored(PlatformIgnore, rawName, ConfigScope.Service) || IgnoreRules.IsIgnored(keep, key, ConfigScope.Service);

    private static string Canonical(string name) => name.Replace("__", ":", StringComparison.Ordinal);

    private static ConfigValue ParseValue(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.StartsWith(RefPrefix, StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith(')'))
        {
            var parts = trimmed[RefPrefix.Length..^1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                .ToDictionary(p => p[0], p => p[1], StringComparer.OrdinalIgnoreCase);
            if (parts.TryGetValue("SecretUri", out var uri) && Uri.TryCreate(uri, UriKind.Absolute, out var secretUri))
            {
                return new ConfigValue.KeyVaultRef(secretUri);
            }

            if (parts.TryGetValue("VaultName", out var vault) && parts.TryGetValue("SecretName", out var name) && VaultNamePattern().IsMatch(vault))
            {
                return new ConfigValue.KeyVaultRef(new Uri($"https://{vault}.vault.azure.net/secrets/{name}"));
            }
        }

        return new ConfigValue.Plain(value);
    }

    private static string FormatValue(ConfigValue value, string key) => value switch
    {
        ConfigValue.Plain plain => plain.Value,
        ConfigValue.KeyVaultRef reference => $"{RefPrefix}SecretUri={reference.SecretUri.AbsoluteUri})",
        _ => throw new ArgumentException($"The value of '{key}' cannot be written to App Settings.", nameof(value)),
    };

    [GeneratedRegex("^[A-Za-z0-9-]+$")]
    private static partial Regex VaultNamePattern();
}
