using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.UseCases;

namespace AzCfg.Ui.Application.Remotes;

/// <summary>Adapter over <see cref="RemoteResolver"/>, <see cref="IProjectSettingsService"/> (<c>project.remote.*</c>) and discovery; no rules of its own.</summary>
public sealed class RemoteService(IProjectSettingsService settings, IUserStateStore state, IResourceDiscovery discovery) : IRemoteService
{
    public const string AppConfiguration = "App Configuration";

    public IReadOnlyList<RemoteOption> Options(ProjectBinding binding, string environment)
    {
        ArgumentNullException.ThrowIfNull(binding);
        return
        [
            new RemoteOption(null, AppConfiguration, null, true),
            .. (binding.Remotes ?? []).OrderBy(r => r.Name, StringComparer.Ordinal).Select(r =>
            {
                var location = r.LocationByEnvironment.FirstOrDefault(p => string.Equals(p.Key, environment, StringComparison.OrdinalIgnoreCase)).Value;
                var app = location is null ? null : AppName(location);
                return new RemoteOption(r.Name, $"App settings of {app ?? r.Name}", app, location is not null);
            }),
        ];
    }

    public ConfigEnvironment Resolve(ProjectBinding binding, ConfigEnvironment env, string? remote) => RemoteResolver.Resolve(env, binding, remote);

    public async Task<IReadOnlyList<AzureResource>> ListAppsAsync(CancellationToken ct) =>
        [.. (await discovery.FindAppsAsync(ct)).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)];

    public async Task<ProjectBinding> SetLocationAsync(ProjectBinding binding, string remote, string environment, string? location, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        await settings.SetAsync(binding.RepoPath, $"project.remote.{remote}.{environment}", location, ct);
        return await ReloadAsync(binding, ct);
    }

    public async Task<ProjectBinding> AddKeepAsync(ProjectBinding binding, string remote, string pattern, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        var current = await ReloadAsync(binding, ct);
        var bound = current.Remotes?.FirstOrDefault(r => string.Equals(r.Name, remote, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Remote '{remote}' is not bound for this project.", nameof(remote));
        var keep = bound.Keep ?? [];
        if (keep.Contains(pattern.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            return current;
        }

        await settings.SetAsync(binding.RepoPath, $"project.remote.{bound.Name}.keep", string.Join(",", keep.Append(pattern.Trim())), ct);
        return await ReloadAsync(binding, ct);
    }

    private async Task<ProjectBinding> ReloadAsync(ProjectBinding binding, CancellationToken ct) =>
        await BindingLookup.ReloadAsync(state, binding, ct) ?? throw new InvalidOperationException($"The project at '{binding.RepoPath}' is not bound.");

    private static string AppName(RemoteLocation location)
    {
        var name = location.Address[(location.Address.LastIndexOf('/') + 1)..];
        return location.Slot is null ? name : $"{name}/{location.Slot}";
    }
}
