using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;

namespace AzCfg.Core.UseCases;

/// <summary>
/// The one binding lookup of CLI and UI (1.4.1). A project's binding is the one keyed by its <c>.csproj</c> folder, else the
/// nearest ancestor binding (up to a root) whose values or secrets target is this very <c>.csproj</c>. A folder that is not a
/// project folder (the repository root, <c>src</c>) takes the binding of the projects under it when they share exactly one.
/// Paths are compared normalised: full path, ignoring case on Windows, without a trailing separator.
/// This is the only caller of <see cref="IUserStateStore.LoadBindingAsync"/> (ADR 0013 amendment 3). After resolving, everything keyed by
/// the project (saving the binding, snapshots, the manifest) uses <see cref="ProjectBinding.RepoPath"/>, never the path that was passed.
/// </summary>
public static class BindingLookup
{
    private static readonly StringComparison Comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// The binding of <paramref name="csprojPath"/>: its folder's own, else the nearest ancestor's pointing at it, searching no higher
    /// than <paramref name="root"/> (<c>null</c>: the file-system root); <c>null</c> when there is none.
    /// </summary>
    public static async Task<ProjectBinding?> FindForProjectAsync(IUserStateStore state, string csprojPath, string? root, CancellationToken ct)
    {
        var folder = Path.GetDirectoryName(Full(csprojPath));
        if (folder is null)
        {
            return null;
        }

        if (await FindOwnAsync(state, folder, ct) is { } own)
        {
            return own;
        }

        var top = root is null ? null : Full(root);
        for (var dir = Path.GetDirectoryName(folder); dir is not null && (top is null || IsUnder(dir, top)); dir = Path.GetDirectoryName(dir))
        {
            if (await FindOwnAsync(state, dir, ct) is { } ancestor && PointsAt(ancestor, csprojPath))
            {
                return ancestor;
            }
        }

        return null;
    }

    /// <summary>
    /// The binding for <paramref name="folder"/> when it has none of its own: of the projects directly in it (a project folder), else
    /// of every project under it. <c>null</c> when none is bound; throws <see cref="InvalidOperationException"/> naming the bound
    /// folders when the projects have different bindings.
    /// </summary>
    public static async Task<ProjectBinding?> FindForFolderAsync(
        IUserStateStore state, string folder, IReadOnlyList<ProjectInfo> projects, CancellationToken ct)
    {
        var top = Full(folder);
        var under = projects.Where(p => Path.GetDirectoryName(Full(p.CsprojPath)) is { } dir && IsUnder(dir, top)).ToList();
        var direct = under.Where(p => Same(Path.GetDirectoryName(Full(p.CsprojPath))!, top)).ToList();

        var found = new List<ProjectBinding>();
        foreach (var project in direct.Count > 0 ? direct : under)
        {
            if (await FindForProjectAsync(state, project.CsprojPath, null, ct) is { } binding && !found.Any(f => Same(f.RepoPath, binding.RepoPath)))
            {
                found.Add(binding);
            }
        }

        return found switch
        {
            [] => null,
            [var only] => only,
            _ => throw new InvalidOperationException(
                $"Several bound projects are under '{top}': {string.Join(", ", found.Select(b => $"'{Full(b.RepoPath)}' ({b.Service})"))}. "
                + "Run azcfg from one project's folder or pass --project <path>."),
        };
    }

    /// <summary>
    /// The binding a user means by <paramref name="path"/> (<c>--project</c>): for a <c>.csproj</c> file see
    /// <see cref="FindForProjectAsync"/>; for a folder its own binding, else that of the projects <paramref name="detector"/> finds in it
    /// (<see cref="FindForFolderAsync"/>). <c>null</c> when none is bound; several differently bound projects are an
    /// <see cref="InvalidOperationException"/> naming them.
    /// </summary>
    public static async Task<ProjectBinding?> FindForPathAsync(IUserStateStore state, IProjectDetector detector, string path, CancellationToken ct)
    {
        if (path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            return await FindForProjectAsync(state, path, null, ct);
        }

        if (await FindOwnAsync(state, path, ct) is { } own)
        {
            return own;
        }

        return await FindForFolderAsync(state, path, await detector.DetectAsync(path, ct), ct);
    }

    /// <summary>The binding keyed by exactly <paramref name="folder"/> (no ancestor or descendant search); <c>null</c> when there is none.</summary>
    public static Task<ProjectBinding?> FindOwnAsync(IUserStateStore state, string folder, CancellationToken ct) =>
        state.LoadBindingAsync(folder, ct);

    /// <summary>The current stored state of an already resolved <paramref name="binding"/>, by its <see cref="ProjectBinding.RepoPath"/>; <c>null</c> when it is gone.</summary>
    public static Task<ProjectBinding?> ReloadAsync(IUserStateStore state, ProjectBinding binding, CancellationToken ct) =>
        state.LoadBindingAsync(binding.RepoPath, ct);

    /// <summary>Every bound project of this user, ordered by path (ADR 0023 D7).</summary>
    public static Task<IReadOnlyList<ProjectBinding>> ListAsync(IUserStateStore state, CancellationToken ct) => state.ListBindingsAsync(ct);

    private static bool PointsAt(ProjectBinding binding, string csprojPath) =>
        Same(binding.ValuesTarget.ProjectPath, csprojPath) || Same(binding.SecretsTarget.ProjectPath, csprojPath);

    private static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool Same(string left, string right) => string.Equals(Full(left), Full(right), Comparison);

    private static bool IsUnder(string dir, string root)
    {
        var full = Full(dir);
        return string.Equals(full, root, Comparison) || full.StartsWith(root + Path.DirectorySeparatorChar, Comparison);
    }
}
