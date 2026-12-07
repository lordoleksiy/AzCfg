using System.Text;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.UseCases;
using Microsoft.Extensions.Configuration;

namespace AzCfg.Infrastructure.Local;

/// <summary>
/// Base for local targets backed by a nested JSON file (<see cref="LocalFileFormat.NestedJson"/>, ADR 0006).
/// Reading uses <c>Microsoft.Extensions.Configuration.Json</c>, which already flattens nested objects into
/// colon-separated keys; a key whose leaf is marked <c>//@global</c> (<see cref="JsonProjection.ReadGlobalMarkers"/>, ignoring
/// case) reads with <see cref="ConfigScope.Global"/> (ADR 0009). Writing uses <see cref="JsonProjection.ToNestedJsonText"/>
/// (indented, global values marked) for a new file; an existing file is edited in place by <see cref="PatchAsync"/> (ADR 0019). A missing file reads as an empty list.
/// <see cref="CanHandle"/> and <see cref="InspectAsync"/> are left to derived classes, since they differ per target kind
/// (file location, project applicability, secret safety).
/// </summary>
public abstract class JsonFileTarget : IPatchableLocalTarget, ILocalFileLocator
{
    public abstract LocalTargetKind Kind { get; }

    public abstract bool CanHandle(ProjectInfo project);

    public abstract Task<LocalTargetOption> InspectAsync(LocalTargetBinding target, CancellationToken ct);

    public abstract Task EnsureGitIgnoredAsync(LocalTargetBinding target, CancellationToken ct);

    public Task<IReadOnlyList<LocalValue>> ReadAsync(LocalTargetBinding target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ct.ThrowIfCancellationRequested();

        var path = GetReadFilePath(target);
        if (path is null || !File.Exists(path))
        {
            return Task.FromResult<IReadOnlyList<LocalValue>>([]);
        }

        var configuration = new ConfigurationBuilder()
            .AddJsonFile(path, optional: true)
            .Build();

        var globals = JsonProjection.ReadGlobalMarkers(File.ReadAllText(path));
        IReadOnlyList<LocalValue> values = configuration.AsEnumerable()
            .Where(pair => pair.Value is not null)
            .Select(pair => new LocalValue(pair.Key, pair.Value!, globals.Contains(pair.Key) ? ConfigScope.Global : ConfigScope.Service))
            .ToList();

        return Task.FromResult(values);
    }

    /// <summary>
    /// Creates a missing file (indented nested JSON, global values marked); an existing file is changed only by
    /// <see cref="PatchAsync"/> (ADR 0019 D1), so this throws <see cref="InvalidOperationException"/> for it.
    /// </summary>
    public virtual async Task WriteAsync(LocalTargetBinding target, IReadOnlyList<LocalValue> values, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(values);
        ct.ThrowIfCancellationRequested();

        if (GetReadFilePath(target) is { } existing && File.Exists(existing))
        {
            throw new InvalidOperationException($"{Path.GetFileName(existing)} exists; it is patched in place, never rewritten.");
        }

        await PatchableJsonFile.CreateAsync(GetFilePath(target), Create(values), ct);
    }

    public Task<PatchCheck> CheckPatchAsync(LocalTargetBinding target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);

        return PatchableJsonFile.CheckAsync(GetReadFilePath(target), Section, ct);
    }

    public Task<LocalFileStamp> StampAsync(LocalTargetBinding target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);

        return LocalFileStamps.ReadAsync(StampPath(target), ct);
    }

    public Task PatchAsync(LocalTargetBinding target, LocalPatch patch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(patch);

        return PatchableJsonFile.PatchAsync(GetReadFilePath(target), StampPath(target), () => GetFilePath(target), patch, Section, Create, ct);
    }

    (string? ReadPath, string FileName, string? Section) ILocalFileLocator.Locate(LocalTargetBinding target) =>
        (GetReadFilePath(target), Path.GetFileName(StampPath(target)), Section);

    /// <summary>The object that holds the keys (<c>null</c> = the document root); other parts of the file are never touched.</summary>
    protected virtual string? Section => null;

    /// <summary>The path stamped and verified; <see cref="GetFilePath"/> unless that has side effects.</summary>
    protected virtual string StampPath(LocalTargetBinding target) => GetReadFilePath(target) ?? GetFilePath(target);

    /// <summary>The content of a new file holding <paramref name="values"/>.</summary>
    protected virtual byte[] Create(IReadOnlyList<LocalValue> values) => Encoding.UTF8.GetBytes(JsonProjection.ToNestedJsonText(values));

    /// <summary>File to read, or <c>null</c> when there is none yet. Defaults to <see cref="GetFilePath"/>.</summary>
    protected virtual string? GetReadFilePath(LocalTargetBinding target) => GetFilePath(target);

    /// <summary>Resolves the JSON file path for a binding. Derived classes know where their file lives.</summary>
    protected abstract string GetFilePath(LocalTargetBinding target);
}
