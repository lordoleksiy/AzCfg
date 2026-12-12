using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Layout;
using AzCfg.Ui.Application.Operations;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Workspace;
using AzCfg.Ui.Features.Platform;
using AzCfg.Ui.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;
using Icons = Microsoft.FluentUI.AspNetCore.Components.Icons;

namespace AzCfg.Ui.Features.Workspace;

/// <summary>
/// WORKSPACE sidebar section (§2.3): the tree Solution → Project → config files. A bound project shows its active environment (or
/// "not active") and, once its view is loaded, the counters ↑ local ↓ remote ! conflicts; an unbound application project shows
/// "unbound"; libraries are dimmed. Clicking a bound project opens its tab; clicking an unbound application project starts the
/// bind wizard first (§2.8 step 3). <c>local.settings.json</c> is a bindable target like the other files. A project shared via
/// <c>azcfg.json</c> carries the badge "shared (azcfg.json)"; one whose manifest cannot be applied shows "azcfg.json error" (the
/// reason in its tooltip and the selection panel); one whose binding differs from its <c>azcfg.json</c> shows "azcfg.json changed"
/// until Apply azcfg.json. The selection panel offers Share with team for a bound project not shared yet.
/// S1a: the filter box (palette "Filter projects", <c>Esc</c> clears) and chips Apps · Bound · Shared narrow the tree
/// (<see cref="WorkspaceTreeFilter"/>) and are saved per workspace root through <see cref="ILayoutStore"/>; the applying
/// <c>azcfg.json</c> is a row of each project; bound target files are accented with <c>values</c>/<c>secrets</c> badges and open the
/// project in Browse filtered to that source. S2c: every file row is clickable — <c>appsettings.json</c> (when not a target) and
/// <c>appsettings.{Env}.json</c> open Browse with the Layers filter of that file (<see cref="ConfigFileTargets"/>).
/// </summary>
public sealed partial class WorkspaceSection : IDisposable
{
    private const string LooseId = "loose";
    private const string SharedBadge = "shared (azcfg.json)";
    private const string ManifestErrorBadge = "azcfg.json error";
    private const string ManifestChangedBadge = "azcfg.json changed";
    private readonly HashSet<string> _open = new(StringComparer.Ordinal);
    private readonly HashSet<ProjectSession> _hooked = [];
    private string? _root;
    private int _generation;
    private ExplorerFilter _filter = ExplorerFilter.None;
    private ElementReference _filterInput;
    private IDisposable? _filterCommand;

    [Inject] private ILayoutStore Layouts { get; set; } = default!;

    [Inject] private LayoutState Layout { get; set; } = default!;

    [Inject] private WorkspaceState Workspace { get; set; } = default!;

    [Inject] private ProjectSessions Sessions { get; set; } = default!;

    [Inject] private TabsState Tabs { get; set; } = default!;

    [Inject] private WorkbenchNavigator Navigator { get; set; } = default!;

    [Inject] private ICommandRegistry Commands { get; set; } = default!;

    [Inject] private IBindingFlow Binding { get; set; } = default!;

    [Inject] private WorkspaceActions Actions { get; set; } = default!;

    [Inject] private IOperationRunner Runner { get; set; } = default!;

    [Inject] private IJSRuntime JS { get; set; } = default!;

    [Inject] private NavigationManager Navigation { get; set; } = default!;

    private string RootName => Workspace.Tree is { } tree ? Path.GetFileName(Path.TrimEndingDirectorySeparator(tree.RootPath)) is { Length: > 0 } name ? name : tree.RootPath : "No folder open";

    private ProjectNode? SelectedNode => Workspace.SelectedProjectId is { } id ? Workspace.FindProject(id) : null;

    protected override async Task OnInitializedAsync()
    {
        Workspace.Changed += OnChanged;
        Sessions.Changed += OnChanged;
        Runner.Changed += OnChanged;
        _filterCommand = Commands.Register(new UiCommand(CommandIds.WorkspaceFilter, "Filter projects", "Workspace",
            KeyBindings.ShortcutOf(CommandIds.WorkspaceFilter), FocusFilterAsync, () => Workspace.Tree is not null));
        if (Prepare())
        {
            await RestoreFilterAsync();
        }

        // azcfg ui [PATH] (1.4.1): the login redirect carries the launch request id; it is taken once per host.
        await Actions.LaunchAsync(LaunchId());
        await Actions.AutoOpenAsync();
    }

    private string? LaunchId()
    {
        var query = new Uri(Navigation.Uri).Query.TrimStart('?');
        return query.Split('&').Select(p => p.Split('=', 2)).FirstOrDefault(p => p is ["launch", _])?[1];
    }

    /// <summary>
    /// A newly opened folder starts with its solutions expanded and its saved explorer filter (restored by the caller when this returns
    /// <c>true</c>); sessions of the tree's projects are watched for counters.
    /// </summary>
    private bool Prepare()
    {
        var opened = false;
        if (Workspace.Tree is { } tree && tree.RootPath != _root)
        {
            _root = tree.RootPath;
            _filter = ExplorerFilter.None;
            _open.Clear();
            foreach (var solution in tree.Solutions)
            {
                _open.Add($"sln:{solution.Solution.Path}");
            }

            _open.Add(LooseId);
            _generation++;
            opened = true;
        }

        foreach (var node in AllProjects())
        {
            if (Sessions.TryGet(node.Id, out var session) && _hooked.Add(session))
            {
                session.Changed += OnChanged;
            }
        }

        return opened;
    }

    private async Task RestoreFilterAsync()
    {
        if (_root is not { } root)
        {
            return;
        }

        var layout = await Layouts.LoadAsync(CancellationToken.None);
        if (root == _root)
        {
            _filter = layout.ExplorerFor(root);
        }
    }

    private async Task SetFilterAsync(ExplorerFilter filter)
    {
        _filter = filter;
        if (_root is { } root)
        {
            await Layouts.UpdateAsync(layout => layout.WithExplorer(root, filter), CancellationToken.None);
        }
    }

    private Task OnFilterInputAsync(ChangeEventArgs e) =>
        SetFilterAsync(_filter with { Text = e.Value as string is { Length: > 0 } text ? text : null });

    private Task OnFilterKeyDownAsync(KeyboardEventArgs e) =>
        e.Key == "Escape" && _filter.Text is not null ? SetFilterAsync(_filter with { Text = null }) : Task.CompletedTask;

    private async Task FocusFilterAsync()
    {
        if (!Layout.SidebarVisible)
        {
            Layout.ToggleSidebar();
        }

        await InvokeAsync(StateHasChanged);
        await _filterInput.FocusAsync();
    }

    private string NoMatchText => string.IsNullOrWhiteSpace(_filter.Text) ? "No projects match the filter" : $"No projects match ‘{_filter.Text.Trim()}’";

    private static ButtonAppearance ChipAppearance(bool on) => on ? ButtonAppearance.Primary : ButtonAppearance.Outline;

    private static string Pressed(bool on) => on ? "true" : "false";

    private IEnumerable<ProjectNode> AllProjects() =>
        Workspace.Tree is { } tree ? tree.Solutions.SelectMany(s => s.Projects).Concat(tree.LooseProjects) : [];

    private static string Key(string parent, ProjectNode node) => $"{parent}|{node.Id}";

    private bool IsOpen(string id) => _open.Contains(id);

    private void SetOpen(string id, bool open)
    {
        if (open)
        {
            _open.Add(id);
        }
        else
        {
            _open.Remove(id);
        }
    }

    private void CollapseAll()
    {
        _open.Clear();
        _generation++;
    }

    private string ProjectText(ProjectNode node)
    {
        if (node.Project.Project.IsLibrary)
        {
            return node.Project.Project.Name;
        }

        var badge = node.ManifestChange is not null ? $" · {SharedBadge} · {ManifestChangedBadge}"
            : node.IsShared ? $" · {SharedBadge}"
            : node.ManifestError is not null ? $" · {ManifestErrorBadge}"
            : string.Empty;
        if (node.Binding is not { } binding)
        {
            return $"{node.Project.Project.Name} · unbound{badge}";
        }

        var counters = Counters(node.Id, binding);
        return $"{node.Project.Project.Name} · {binding.ActiveEnvironment ?? "no active env"}{(counters.Length > 0 ? $" {counters}" : string.Empty)}{badge}";
    }

    /// <summary>"↑1 ↓2 !1" from the session's summary or cached view of the active environment; empty when neither is loaded.</summary>
    private string Counters(string projectId, ProjectBinding binding)
    {
        if (binding.ActiveEnvironment is not { } active || !Sessions.TryGet(projectId, out var session))
        {
            return string.Empty;
        }

        if (session.Summary is { IsActive: true } summary && string.Equals(summary.Environment, active, StringComparison.OrdinalIgnoreCase))
        {
            return Format(summary.LocalChanges, summary.RemoteChanges, summary.Conflicts.Count);
        }

        if (session.View is not { IsRemoteOnly: false } view
            || !string.Equals(view.Environment.Name, active, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        var outgoing = view.Rows.Count(r => r.Status is DiffKind.LocalAdded or DiffKind.LocalModified or DiffKind.LocalDeleted);
        var incoming = view.Rows.Count(r => r.Status is DiffKind.RemoteAdded or DiffKind.RemoteModified or DiffKind.RemoteDeleted);
        var conflicts = view.Rows.Count(r => r.Status == DiffKind.Conflict);
        return Format(outgoing, incoming, conflicts);
    }

    private static string Format(int outgoing, int incoming, int conflicts) =>
        string.Join(' ', new[] { outgoing > 0 ? $"↑{outgoing}" : null, incoming > 0 ? $"↓{incoming}" : null, conflicts > 0 ? $"!{conflicts}" : null }.Where(s => s is not null));

    private static string ProjectTip(ProjectNode node)
    {
        var tip = node.Project.Project.IsLibrary
            ? $"{node.Project.Project.CsprojPath} — library or test project: no local targets"
            : node.Binding is { } binding ? $"{node.Project.Project.CsprojPath} — service ‘{binding.Service}’" : $"{node.Project.Project.CsprojPath} — not bound to a service yet";
        return node.ManifestChange is { } change ? $"{tip}; {node.ManifestPath} differs (service ‘{change.ManifestService}’): apply it from the selection panel"
            : node.ManifestPath is { } manifest ? $"{tip}; shared via {manifest}"
            : node.ManifestError is { } error ? $"{tip}; {error}"
            : tip;
    }

    /// <summary>
    /// The file name (<c>user-secrets</c> for the secrets store); the manifest by its path relative to the project folder plus
    /// "shared" when it names this project.
    /// </summary>
    private static string FileText(ProjectNode node, ConfigFileInfo file)
    {
        var name = file.Kind switch
        {
            ConfigFileKind.UserSecrets => "user-secrets",
            ConfigFileKind.Manifest => ManifestText(node, file),
            _ => Path.GetFileName(file.Path),
        };
        return $"{name}{(file.Exists ? string.Empty : " (not created)")}";
    }

    private static string ManifestText(ProjectNode node, ConfigFileInfo file)
    {
        var projectDir = Path.GetDirectoryName(node.Project.Project.CsprojPath) ?? string.Empty;
        var relative = Path.GetRelativePath(projectDir, file.Path).Replace('\\', '/');
        return node.IsShared ? $"{relative} · shared" : relative;
    }

    /// <summary>"values" and/or "secrets" when the file is a bound local target of the project; empty otherwise.</summary>
    private static IReadOnlyList<string> Roles(ProjectNode node, ConfigFileInfo file) => ConfigFileTargets.Roles(node.Binding, file);

    private static Icon FileIcon(ConfigFileInfo file) => file.Kind switch
    {
        ConfigFileKind.UserSecrets => new Icons.Regular.Size16.Key(),
        ConfigFileKind.Manifest => new Icons.Regular.Size16.Settings(),
        _ => new Icons.Regular.Size16.Document(),
    };

    /// <summary>
    /// Every config file row opens the project (ADR 0017 D6): a bound target in Browse filtered to that source; a non-target
    /// <c>appsettings.json</c> / <c>appsettings.{Env}.json</c> in Browse with the Layers filter of that file (and the runtime
    /// environment that loads it); any other file (an unbound local file) opens the project as it is. An unbound project starts
    /// the bind wizard first. The manifest row is informational.
    /// </summary>
    private async Task OnFileSelected(ProjectNode node, ConfigFileInfo file, bool selected)
    {
        if (!selected || node.Project.Project.IsLibrary || file.Kind == ConfigFileKind.Manifest)
        {
            return;
        }

        Workspace.SelectProject(node.Id);
        await Actions.RememberAsync(node.Id);
        if (node.Binding is null && !await Binding.BindAsync(node.Id))
        {
            return;
        }

        var binding = Workspace.FindProject(node.Id)?.Binding;
        if (ConfigFileTargets.TargetOf(binding, file) is { } target)
        {
            Navigator.OpenProject(node.Id, source: LocalSources.Of(target), lens: target);
        }
        else if (ConfigFileTargets.LayerOf(file) is { } layer)
        {
            Navigator.OpenProject(node.Id, layer: layer.FileName, runtimeEnvironment: layer.RuntimeEnvironment, lens: LayerFile(binding, layer.FileName));
        }
        else
        {
            Navigator.OpenProject(node.Id);
        }
    }

    /// <summary>The tracked <c>appsettings*.json</c> of a layer row as a file for the File lens (ADR 0021 D1); null without a binding.</summary>
    private static LocalTargetBinding? LayerFile(ProjectBinding? binding, string fileName) => binding is null ? null
        : new LocalTargetBinding(LocalTargetKind.AppSettings, binding.ValuesTarget.ProjectPath, LocalFileFormat.NestedJson,
            string.Equals(fileName, "appsettings.json", StringComparison.OrdinalIgnoreCase) ? null : fileName);

    private async Task OnProjectSelected(ProjectNode node, bool selected)
    {
        if (!selected)
        {
            return;
        }

        Workspace.SelectProject(node.Id);
        if (node.Project.Project.IsLibrary)
        {
            return;
        }

        await Actions.RememberAsync(node.Id);

        if (node.Binding is null && !await Binding.BindAsync(node.Id))
        {
            return;
        }

        Navigator.OpenProject(node.Id);
    }

    private async Task CopyPathAsync(ProjectNode node) =>
        await JS.InvokeVoidAsync("navigator.clipboard.writeText", Path.GetDirectoryName(node.Project.Project.CsprojPath) ?? node.Project.Project.CsprojPath);

    private void OnChanged() => InvokeAsync(async () =>
    {
        if (Prepare())
        {
            StateHasChanged();
            await RestoreFilterAsync();
            await Actions.AutoOpenAsync();
        }

        StateHasChanged();
    });

    public void Dispose()
    {
        _filterCommand?.Dispose();
        Workspace.Changed -= OnChanged;
        Sessions.Changed -= OnChanged;
        Runner.Changed -= OnChanged;
        foreach (var session in _hooked)
        {
            session.Changed -= OnChanged;
        }
    }
}
