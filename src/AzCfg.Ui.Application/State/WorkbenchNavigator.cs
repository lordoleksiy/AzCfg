using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.State;

/// <summary>Opens workbench tabs and positions project sessions (palette, links, cross-feature navigation).</summary>
public sealed class WorkbenchNavigator(TabsState tabs, ProjectSessions sessions, WorkspaceState workspace)
{
    /// <summary>
    /// Opens/activates the project tab (title = project name, else the .csproj file name) and applies the optional env, mode
    /// and selected key to its session. A <paramref name="source"/> (a <c>LocalSources</c> name) switches to Browse and sets
    /// <see cref="ProjectSession.SourceFilter"/> (the explorer's target-file rows). A <paramref name="layer"/> (a config file name,
    /// ADR 0017 D6) switches to Browse and sets <see cref="ProjectSession.LayerFilter"/> (the explorer's non-target file rows);
    /// <paramref name="runtimeEnvironment"/> sets <see cref="ProjectSession.RuntimeEnvironment"/> first, so an
    /// <c>appsettings.{Env}.json</c> layer is loaded. A <paramref name="lens"/> file (ADR 0021 D1) switches to Browse and shows it in the
    /// File lens.
    /// </summary>
    public void OpenProject(
        string projectId,
        string? environment = null,
        ProjectMode? mode = null,
        string? key = null,
        string? source = null,
        string? layer = null,
        string? runtimeEnvironment = null,
        LocalTargetBinding? lens = null)
    {
        var title = workspace.FindProject(projectId)?.Project.Project.Name ?? Path.GetFileNameWithoutExtension(projectId);
        tabs.Open(new TabDescriptor(TabKind.Project, projectId), title);
        var session = sessions.GetOrCreate(projectId);
        if (environment is not null)
        {
            session.SetEnvironment(environment);
        }

        if (mode is { } m)
        {
            session.SetMode(m);
        }

        if (key is not null)
        {
            session.Select(key);
        }

        if (runtimeEnvironment is not null)
        {
            session.SetRuntimeEnvironment(runtimeEnvironment);
        }

        if (source is not null)
        {
            session.SetMode(ProjectMode.Browse);
            session.SetSourceFilter(source);
        }
        else if (layer is not null)
        {
            session.SetMode(ProjectMode.Browse);
            session.SetLayerFilter(layer);
        }

        if (lens is not null)
        {
            session.SetMode(ProjectMode.Browse);
            session.SetLensFile(lens);
        }
    }

    public void OpenSettings() => tabs.Open(new TabDescriptor(TabKind.Settings), "Settings");

    public void OpenWelcome() => tabs.Open(new TabDescriptor(TabKind.Welcome), "Welcome");

    /// <summary>The Review plan tab of the plan <paramref name="planId"/> (ADR 0024 D7); an open tab of the same plan is activated.</summary>
    public void OpenPlanReview(string planId, string title) => tabs.Open(new TabDescriptor(TabKind.PlanReview, PlanId: planId), title);

    /// <summary>The environment map (ADR 0023): the home tab once environments are set up.</summary>
    public void OpenMap() => tabs.Open(new TabDescriptor(TabKind.Map), "Map");
}
