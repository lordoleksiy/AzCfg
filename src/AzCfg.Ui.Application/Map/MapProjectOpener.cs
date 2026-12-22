using AzCfg.Core.Map;
using AzCfg.Ui.Application.Operations;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Workspace;

namespace AzCfg.Ui.Application.Map;

/// <summary>
/// Opens the project bound to a map service. When it is not in the opened workspace its folder is opened first, as Welcome opens a
/// recent folder (this replaces the tree); a failure is returned, never thrown.
/// </summary>
public sealed class MapProjectOpener(IWorkspaceService workspaceService, WorkspaceState workspace, WorkbenchNavigator navigator, IOperationRunner runner)
{
    public async Task<MapProjectOpenResult> OpenAsync(MapProject project, string? key, CancellationToken ct)
    {
        if (workspace.FindProject(project.ProjectPath) is null)
        {
            var folder = Path.GetDirectoryName(project.ProjectPath);
            if (string.IsNullOrEmpty(folder))
            {
                folder = project.RepoPath;
            }

            var result = await runner.RunAsync($"Open {Path.GetFileName(folder)}", OperationKind.Read, token => workspaceService.OpenAsync(folder, token), ct);
            switch (result)
            {
                case OperationResult<WorkspaceTree>.Success success:
                    workspace.SetTree(success.Value);
                    break;
                case OperationResult<WorkspaceTree>.Failed failed:
                    return new MapProjectOpenResult(false, $"Could not open {folder}: {failed.Message}");
                default:
                    return new MapProjectOpenResult(false, $"Opening {folder} was cancelled");
            }

            if (workspace.FindProject(project.ProjectPath) is null)
            {
                return new MapProjectOpenResult(false, $"The project {Path.GetFileName(project.ProjectPath)} was not found in {folder}");
            }
        }

        navigator.OpenProject(project.ProjectPath, key: key);
        return new MapProjectOpenResult(true);
    }
}
