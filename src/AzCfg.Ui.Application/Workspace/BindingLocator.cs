using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.UseCases;

namespace AzCfg.Ui.Application.Workspace;

/// <summary>
/// Finds the binding of a project (G4) by the Core <see cref="BindingLookup"/> rule the CLI uses too: the binding keyed by the
/// project's folder, else the nearest ancestor binding up to the workspace root whose targets point at this very <c>.csproj</c>.
/// An accepted binding is used as is.
/// </summary>
public sealed class BindingLocator(IUserStateStore state)
{
    public Task<ProjectBinding?> FindAsync(string csprojPath, string workspaceRoot, CancellationToken ct) =>
        BindingLookup.FindForProjectAsync(state, csprojPath, workspaceRoot, ct);
}
