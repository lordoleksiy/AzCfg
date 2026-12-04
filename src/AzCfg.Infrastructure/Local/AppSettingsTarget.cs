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
public sealed class AppSettingsTarget : JsonFileTarget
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

    protected override string GetFilePath(LocalTargetBinding target) => AppSettingsLocalTarget.ResolvePath(target);
}
