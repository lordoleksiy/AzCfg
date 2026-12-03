using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Ui.Application.Remotes;

namespace AzCfg.Ui.Tests.Features.Project.Fakes;

/// <summary>
/// <see cref="IRemoteService"/> over <see cref="RemoteResolver"/> with <see cref="Apps"/> as the discoverable apps; <see cref="SetLocationAsync"/>
/// records its calls and returns the binding with the location set or unset (no persistence).
/// </summary>
internal sealed class FakeRemoteService : IRemoteService
{
    public IReadOnlyList<AzureResource> Apps { get; set; } = [];

    public List<(string Remote, string Environment, string? Location)> Saved { get; } = [];

    public static AzureResource App(string name) =>
        new($"/subscriptions/sub/resourceGroups/rg-{name}/providers/Microsoft.Web/sites/{name}", name, new Uri($"https://{name}.azurewebsites.net"), "sub", $"rg-{name}", new Dictionary<string, string>());

    public static RemoteBinding Remote(string name, string env, string app, IReadOnlyList<string>? keep = null) =>
        new(name, RemoteKind.AppServiceSettings, new Dictionary<string, RemoteLocation> { [env] = RemoteResolver.ParseLocation(App(app).Id) }, keep);

    public IReadOnlyList<RemoteOption> Options(ProjectBinding binding, string environment) =>
    [
        new RemoteOption(null, RemoteService.AppConfiguration, null, true),
        .. (binding.Remotes ?? []).OrderBy(r => r.Name, StringComparer.Ordinal).Select(r =>
        {
            var location = r.LocationByEnvironment.FirstOrDefault(p => string.Equals(p.Key, environment, StringComparison.OrdinalIgnoreCase)).Value;
            var app = location is null ? null : location.Address[(location.Address.LastIndexOf('/') + 1)..];
            return new RemoteOption(r.Name, $"App settings of {app ?? r.Name}", app, location is not null);
        }),
    ];

    public ConfigEnvironment Resolve(ProjectBinding binding, ConfigEnvironment env, string? remote) => RemoteResolver.Resolve(env, binding, remote);

    public Task<IReadOnlyList<AzureResource>> ListAppsAsync(CancellationToken ct) => Task.FromResult(Apps);

    public Task<ProjectBinding> SetLocationAsync(ProjectBinding binding, string remote, string environment, string? location, CancellationToken ct)
    {
        Saved.Add((remote, environment, location));
        var remotes = (binding.Remotes ?? []).Where(r => !string.Equals(r.Name, remote, StringComparison.OrdinalIgnoreCase)).ToList();
        var existing = binding.Remotes?.FirstOrDefault(r => string.Equals(r.Name, remote, StringComparison.OrdinalIgnoreCase));
        var locations = new Dictionary<string, RemoteLocation>(existing?.LocationByEnvironment ?? new Dictionary<string, RemoteLocation>(), StringComparer.OrdinalIgnoreCase);
        if (location is null)
        {
            locations.Remove(environment);
        }
        else
        {
            locations[environment] = RemoteResolver.ParseLocation(location);
        }

        if (locations.Count > 0)
        {
            remotes.Add(new RemoteBinding(remote, RemoteKind.AppServiceSettings, locations, existing?.Keep));
        }

        return Task.FromResult(binding with { Remotes = remotes });
    }

    public Task<ProjectBinding> AddKeepAsync(ProjectBinding binding, string remote, string pattern, CancellationToken ct) =>
        throw new NotSupportedException();
}
