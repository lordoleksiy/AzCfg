using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Remotes;

/// <summary>Remote selection and binding of App Service / Function App remotes for the UI (ADR 0014 amendment 3), over Core.</summary>
public interface IRemoteService
{
    /// <summary>App Configuration first, then every remote of <paramref name="binding"/> ordered by name, for <paramref name="environment"/>.</summary>
    IReadOnlyList<RemoteOption> Options(ProjectBinding binding, string environment);

    /// <summary>
    /// <c>RemoteResolver.Resolve</c>: <c>null</c> returns <paramref name="env"/> unchanged, a name sets <see cref="ConfigEnvironment.Remote"/>.
    /// Throws <see cref="InvalidOperationException"/> for an unknown remote or one without a resource for the environment.
    /// </summary>
    ConfigEnvironment Resolve(ProjectBinding binding, ConfigEnvironment env, string? remote);

    /// <summary>Web Apps and Function Apps visible to the signed-in user (<c>IResourceDiscovery.FindAppsAsync</c>), ordered by name.</summary>
    Task<IReadOnlyList<AzureResource>> ListAppsAsync(CancellationToken ct);

    /// <summary>
    /// <c>config set project.remote.&lt;remote&gt;.&lt;environment&gt; &lt;location&gt;</c> (<c>resource-id[@slot]</c>); <c>null</c> unsets it and a
    /// remote left without environments is removed. Returns the saved binding. Throws <see cref="ArgumentException"/> for an invalid
    /// name or location.
    /// </summary>
    Task<ProjectBinding> SetLocationAsync(ProjectBinding binding, string remote, string environment, string? location, CancellationToken ct);

    /// <summary>"Mark Keep": adds <paramref name="pattern"/> to the remote's <c>keep</c> patterns (case-insensitive duplicate skipped); returns the saved binding.</summary>
    Task<ProjectBinding> AddKeepAsync(ProjectBinding binding, string remote, string pattern, CancellationToken ct);
}
