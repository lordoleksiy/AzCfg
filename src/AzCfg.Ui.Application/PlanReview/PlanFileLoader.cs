using System.Text.Json;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.UseCases;
using AzCfg.Ui.Application.Launch;

namespace AzCfg.Ui.Application.PlanReview;

/// <summary>
/// The only place of the UI that reads a plan file through <see cref="PlanFileSerializer"/>. The path must be a full local path, the file is
/// size-limited and its content is untrusted: every failure becomes a message without a value. The binding comes from the one Core
/// lookup (<see cref="BindingLookup"/>) by the file's service; a project under the launch path wins.
/// </summary>
public sealed class PlanFileLoader(IUserStateStore state, Func<string, PlanFile> read) : IPlanFileLoader
{
    public const int MaxBytes = 4 * 1024 * 1024;

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static PlanFileLoader Create(IUserStateStore state) => new(state, PlanFileSerializer.Read);

    public async Task<PlanFileLoad> LoadAsync(string path, string? preferPath, CancellationToken ct)
    {
        if (LaunchTargets.ReviewPath(path) is not { } full)
        {
            return PlanFileLoad.Failed("The plan file must be given as a full local path.");
        }

        string text;
        try
        {
            var info = new FileInfo(full);
            if (!info.Exists)
            {
                return PlanFileLoad.Failed($"The plan file {info.Name} does not exist.");
            }

            if (info.Length > MaxBytes)
            {
                return PlanFileLoad.Failed($"The plan file {info.Name} is larger than {MaxBytes / (1024 * 1024)} MB.");
            }

            text = await File.ReadAllTextAsync(full, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return PlanFileLoad.Failed("The plan file could not be read.");
        }

        PlanFile file;
        try
        {
            file = read(text);
        }
        catch (PlanFileException e)
        {
            return PlanFileLoad.Failed($"This is not a usable plan file: {e.Message}");
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or ArgumentException)
        {
            return PlanFileLoad.Failed("This is not a usable plan file.");
        }

        var matching = (await BindingLookup.ListAsync(state, ct)).Where(b => string.Equals(b.Service, file.Service, StringComparison.Ordinal)).ToList();
        if (matching.Count == 0)
        {
            return PlanFileLoad.Failed($"No project is bound to the service ‘{Shorten(file.Service)}’ of this plan. Bind a project to it first.");
        }

        var binding = matching.FirstOrDefault(b => preferPath is not null && Related(b.RepoPath, preferPath)) ?? matching[0];
        return new PlanFileLoad(file, binding, null);
    }

    private static string Shorten(string text) => text.Length <= 60 ? text : text[..60] + "…";

    /// <summary>One folder contains the other (or they are the same).</summary>
    private static bool Related(string repoPath, string preferPath) => IsUnder(repoPath, preferPath) || IsUnder(preferPath, repoPath);

    private static bool IsUnder(string path, string root)
    {
        var (p, r) = (Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));
        return string.Equals(p, r, PathComparison) || p.StartsWith(r + Path.DirectorySeparatorChar, PathComparison);
    }
}
