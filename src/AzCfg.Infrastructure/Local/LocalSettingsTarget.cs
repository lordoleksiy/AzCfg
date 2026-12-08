using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.UseCases;

namespace AzCfg.Infrastructure.Local;

/// <summary>
/// <see cref="LocalTargetKind.LocalSettings"/>: Azure Functions <c>local.settings.json</c> next to the project's
/// <c>.csproj</c>, offered only for <see cref="ProjectInfo.IsAzureFunctions"/> projects (ADR 0006).
/// <see cref="LocalFileFormat.FlatDictionary"/>: only the <c>Values</c> section is read and written, keys keep their
/// <c>A:B</c> path as-is; other sections (<c>IsEncrypted</c>, <c>Host</c>, <c>ConnectionStrings</c>) are kept as they were,
/// a missing file is created as <c>{ "IsEncrypted": false, "Values": {} }</c> plus the values, and an existing one is edited only by <see cref="PatchAsync"/> (ADR 0019). No <c>//@global</c> markers are
/// written or read (Functions Core Tools acceptance of comments is not verified), so every value has
/// <see cref="ConfigScope.Service"/>. Secret safety is the same as <see cref="AppSettingsLocalTarget"/>.
/// </summary>
public sealed class LocalSettingsTarget : IPatchableLocalTarget, ILocalFileLocator
{
    private const string FileName = "local.settings.json";
    private const string ValuesSection = "Values";

    private static readonly JsonDocumentOptions ReadOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    public LocalTargetKind Kind => LocalTargetKind.LocalSettings;

    public bool CanHandle(ProjectInfo project) => project.IsAzureFunctions;

    public async Task<LocalTargetOption> InspectAsync(LocalTargetBinding target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);

        var path = GetFilePath(target);
        return new LocalTargetOption(target, File.Exists(path), await GitIgnoreGuard.IsSafeForSecretsAsync(path, ct));
    }

    public async Task<IReadOnlyList<LocalValue>> ReadAsync(LocalTargetBinding target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);

        var path = GetFilePath(target);
        if (!File.Exists(path))
        {
            return [];
        }

        var root = JsonNode.Parse(await File.ReadAllTextAsync(path, ct), documentOptions: ReadOptions) as JsonObject;
        return root?[ValuesSection] is JsonObject values
            ? [.. values.Where(p => p.Value is JsonValue).Select(p => new LocalValue(p.Key, p.Value!.ToString()))]
            : [];
    }

    /// <summary>Creates a missing file; an existing one is changed only by <see cref="PatchAsync"/> (ADR 0019), so this throws <see cref="InvalidOperationException"/> for it.</summary>
    public async Task WriteAsync(LocalTargetBinding target, IReadOnlyList<LocalValue> values, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(values);

        var path = GetFilePath(target);
        if (File.Exists(path))
        {
            throw new InvalidOperationException($"{FileName} exists; it is patched in place, never rewritten.");
        }

        await PatchableJsonFile.CreateAsync(path, Create(values), ct);
    }

    public Task<PatchCheck> CheckPatchAsync(LocalTargetBinding target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);

        return PatchableJsonFile.CheckAsync(GetFilePath(target), ValuesSection, ct);
    }

    public Task<LocalFileStamp> StampAsync(LocalTargetBinding target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);

        return LocalFileStamps.ReadAsync(GetFilePath(target), ct);
    }

    /// <summary>
    /// Sets and removes keys of <c>Values</c> in place (<see cref="JsonPatcher"/> with the <c>Values</c> section): every other
    /// section and every other byte of the file stays as it was; no <c>//@global</c> marker is written. A missing file is created.
    /// </summary>
    public Task PatchAsync(LocalTargetBinding target, LocalPatch patch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(patch);

        var path = GetFilePath(target);
        return PatchableJsonFile.PatchAsync(path, path, () => path, patch, ValuesSection, Create, ct);
    }

    private static byte[] Create(IReadOnlyList<LocalValue> values)
    {
        var section = new JsonObject();
        foreach (var value in values.OrderBy(v => v.Key, StringComparer.Ordinal))
        {
            section.Add(value.Key, value.Value);
        }

        var root = new JsonObject { ["IsEncrypted"] = false, [ValuesSection] = section };
        return Encoding.UTF8.GetBytes(root.ToJsonString(WriteOptions));
    }

    public Task EnsureGitIgnoredAsync(LocalTargetBinding target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);

        return GitIgnoreGuard.EnsureIgnoredAsync(GetFilePath(target), ct);
    }

    (string? ReadPath, string FileName, string? Section) ILocalFileLocator.Locate(LocalTargetBinding target) =>
        (GetFilePath(target), FileName, ValuesSection);

    private static string GetFilePath(LocalTargetBinding target) =>
        Path.Combine(Path.GetDirectoryName(target.ProjectPath) ?? "", FileName);
}
