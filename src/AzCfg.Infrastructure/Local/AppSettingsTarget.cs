using System.Text;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.UseCases;

namespace AzCfg.Infrastructure.Local;

/// <summary>
/// <see cref="LocalTargetKind.AppSettings"/> (ADR 0017 D1, D4): the project's own, usually git-tracked, <c>appsettings.json</c>
/// or <c>appsettings.{Name}.json</c> (<see cref="LocalTargetBinding.FileName"/>) next to the <c>.csproj</c>; an existing file
/// whose name differs only in case keeps its real name. Values only: <see cref="InspectAsync"/> always reports it unsafe for
/// secrets (even when git-ignored), and <see cref="EnsureGitIgnoredAsync"/> never git-ignores it (it belongs in the repo).
/// It is read like any nested JSON target and written only by <see cref="PatchAsync"/> (<see cref="JsonPatcher"/>), which keeps
/// comments, formatting and unmanaged keys, and writes through a temp file in the same directory moved over the target;
/// <see cref="WriteAsync"/> throws <see cref="NotSupportedException"/>.
/// Offered for the same projects as <see cref="AppSettingsLocalTarget"/> (applications with any <c>appsettings*.json</c>).
/// </summary>
public sealed class AppSettingsTarget : JsonFileTarget, IPatchableLocalTarget
{
    public override LocalTargetKind Kind => LocalTargetKind.AppSettings;

    public override bool CanHandle(ProjectInfo project) =>
        !project.IsLibrary
        && Path.GetDirectoryName(project.CsprojPath) is { } directory
        && Directory.Exists(directory)
        && Directory.EnumerateFiles(directory, "*.json")
            .Any(f => Path.GetFileName(f).StartsWith("appsettings", StringComparison.OrdinalIgnoreCase));

    public override Task<LocalTargetOption> InspectAsync(LocalTargetBinding target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ct.ThrowIfCancellationRequested();

        return Task.FromResult(new LocalTargetOption(target, File.Exists(GetFilePath(target)), IsSafeForSecrets: false));
    }

    /// <summary>A no-op: a tracked <c>appsettings*.json</c> must stay in the repository.</summary>
    public override Task EnsureGitIgnoredAsync(LocalTargetBinding target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);

        return Task.CompletedTask;
    }

    public override Task WriteAsync(LocalTargetBinding target, IReadOnlyList<LocalValue> values, CancellationToken ct) =>
        throw new NotSupportedException("A tracked appsettings file is patched in place, never rewritten.");

    public async Task<PatchCheck> CheckPatchAsync(LocalTargetBinding target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);

        var path = GetFilePath(target);
        if (!File.Exists(path))
        {
            return PatchCheck.Ok;
        }

        byte[] content;
        try
        {
            content = await File.ReadAllBytesAsync(path, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return PatchCheck.Blocked($"{Path.GetFileName(path)} cannot be read.");
        }

        var check = JsonPatcher.Check(content);
        return check.CanPatch ? check : PatchCheck.Blocked($"{Path.GetFileName(path)} cannot be patched in place: {check.Reason}.");
    }

    public Task<LocalFileStamp> StampAsync(LocalTargetBinding target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);

        return LocalFileStamps.ReadAsync(GetFilePath(target), ct);
    }

    public async Task PatchAsync(LocalTargetBinding target, LocalPatch patch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(patch);

        var path = GetFilePath(target);
        await LocalFileStamps.VerifyAsync(path, patch.ExpectedStamp, ct);
        if (!File.Exists(path))
        {
            if (patch.Set.Count == 0)
            {
                return;
            }

            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await WriteAtomicallyAsync(path, Encoding.UTF8.GetBytes(JsonProjection.ToNestedJsonText(patch.Set)), ct);
            return;
        }

        var content = await File.ReadAllBytesAsync(path, ct);
        var patched = JsonPatcher.Apply(content, patch);
        if (!ReferenceEquals(patched, content))
        {
            await WriteAtomicallyAsync(path, patched, ct);
        }
    }

    /// <summary>Writes a temp file next to <paramref name="path"/> and moves it over the target, so a failure never leaves a half-written file.</summary>
    private static async Task WriteAtomicallyAsync(string path, byte[] content, CancellationToken ct)
    {
        var temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temp, content, ct);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    protected override string GetFilePath(LocalTargetBinding target) => AppSettingsLocalTarget.ResolvePath(target);
}
