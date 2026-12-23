using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Remotes;
using AzCfg.Core.UseCases;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

/// <summary>
/// Resolves the project binding and target environment (<c>--env</c>, else the binding's active one, else <c>dev</c>); <c>--remote &lt;name&gt;</c> or <c>env@remote</c> selects an App Service / Function App remote (<see cref="RemoteResolver.Resolve"/>).
/// Throws <see cref="InvalidOperationException"/> without a profile, without a binding (unless overridden) or for an environment outside the profile.
/// When the shared <c>azcfg.json</c> switched the service during resolution, the human output says so (<see cref="ManifestNoticeView"/>).
/// </summary>
public abstract class EnvironmentCommandBase<TSettings>(IProjectService projects, IUserStateStore state, IEnvironmentResolver resolver, IAnsiConsole console)
    : AsyncCommand<TSettings> where TSettings : GlobalSettings
{
    protected IProjectService Projects { get; } = projects;

    protected IUserStateStore State { get; } = state;

    protected IAnsiConsole Console { get; } = console;

    protected virtual string? RequestedEnv(TSettings settings) => settings.Env;

    protected virtual Task<ProjectBinding> GetBindingAsync(string repo, ProjectResolution resolution, TSettings settings, CancellationToken ct) =>
        Task.FromResult(resolution.Existing ?? throw new InvalidOperationException("This project is not bound yet. Run 'azcfg pull' first."));

    protected async Task<(ProjectBinding Binding, ConfigEnvironment Env)> ResolveAsync(TSettings settings, CancellationToken ct)
    {
        var profile = await State.LoadProfileAsync(ct) ?? throw new InvalidOperationException("No profile found. Run 'azcfg init' first.");
        var repo = Path.GetFullPath(settings.Project);
        var resolution = await Projects.ResolveAsync(repo, ct);
        ManifestNoticeView.Render(Console, resolution, settings.QuietNotices);
        var binding = await GetBindingAsync(repo, resolution, settings, ct);
        var requested = RequestedEnv(settings) ?? binding.ActiveEnvironment ?? "dev";
        var (name, side) = RemoteResolver.SplitSide(requested);
        var option = (settings as IRemoteSettings)?.Remote;
        if (side is not null && option is not null && !string.Equals(side, option, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"'{requested}' and --remote {option} name different remotes; use one of them.");
        }

        return (binding, RemoteResolver.Resolve(Find(profile, name), binding, side ?? option));
    }

    /// <summary>
    /// Resolves the project and the profile for a plan file (ADR 0024): the target is the environment of the file, so an explicit
    /// <c>--env</c> must name the same one; remotes are not supported.
    /// </summary>
    protected async Task<PlanFileContext> ResolveForPlanFileAsync(TSettings settings, PlanFile file, CancellationToken ct)
    {
        if ((settings as IRemoteSettings)?.Remote is not null || settings.Env?.Contains('@', StringComparison.Ordinal) == true)
        {
            throw new InvalidOperationException("Plan files do not support App Service / Function App remotes.");
        }

        if (settings.Env is { } requested && !requested.Equals(file.Target.Environment, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"--env {requested} differs from the environment of the plan file ('{file.Target.Environment}'); the file decides.");
        }

        var profile = await State.LoadProfileAsync(ct) ?? throw new InvalidOperationException("No profile found. Run 'azcfg init' first.");
        var repo = Path.GetFullPath(settings.Project);
        var resolution = await Projects.ResolveAsync(repo, ct);
        ManifestNoticeView.Render(Console, resolution, settings.QuietNotices);
        var binding = await GetBindingAsync(repo, resolution, settings, ct);
        var environments = resolver.Resolve(profile);
        var target = environments.FirstOrDefault(e => e.Name.Equals(file.Target.Environment, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Environment '{file.Target.Environment}' of the plan file is not in the profile.");
        return new PlanFileContext(binding, environments, target);
    }

    protected async Task<ConfigEnvironment> FindEnvironmentAsync(string name, CancellationToken ct) =>
        Find(await State.LoadProfileAsync(ct) ?? throw new InvalidOperationException("No profile found. Run 'azcfg init' first."), name);

    private ConfigEnvironment Find(UserProfile profile, string name) =>
        resolver.Resolve(profile).FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Environment '{name}' is not in the profile.");
}
