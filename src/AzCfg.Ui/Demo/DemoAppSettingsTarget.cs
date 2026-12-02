using System.Text.Json;
using System.Text.Json.Nodes;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.UseCases;

namespace AzCfg.Ui.Demo;

/// <summary>
/// Demo-only stand-in for the <see cref="LocalTargetKind.AppSettings"/> target (ADR 0017 D1) until Infrastructure ships the real
/// in-place patcher: registered after <c>AddAzCfg</c>, so a real target of that kind registered there is found first and wins.
/// Reads nested JSON (comments skipped) as <c>A:B</c> keys; a write or patch sets only the given keys (and removes the patch's
/// removals), leaving every other key — <c>Logging</c>, <c>AllowedHosts</c> — in place. The demo files have no comments. Never safe
/// for secrets; never git-ignored.
/// </summary>
public sealed class DemoAppSettingsTarget : IPatchableLocalTarget
{
    private static readonly JsonDocumentOptions ReadOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    public LocalTargetKind Kind => LocalTargetKind.AppSettings;

    public bool CanHandle(ProjectInfo project) => !project.IsLibrary && project.Kind != ProjectKind.Functions;

    public Task<LocalTargetOption> InspectAsync(LocalTargetBinding target, CancellationToken ct) =>
        Task.FromResult(new LocalTargetOption(target, File.Exists(PathOf(target)), IsSafeForSecrets: false));

    public async Task<IReadOnlyList<LocalValue>> ReadAsync(LocalTargetBinding target, CancellationToken ct)
    {
        var path = PathOf(target);
        if (!File.Exists(path))
        {
            return [];
        }

        var root = JsonNode.Parse(await File.ReadAllTextAsync(path, ct), documentOptions: ReadOptions);
        var values = new List<LocalValue>();
        Flatten(root, null, values);
        return values;
    }

    public Task WriteAsync(LocalTargetBinding target, IReadOnlyList<LocalValue> values, CancellationToken ct) =>
        PatchAsync(target, new LocalPatch(values, []), ct);

    public Task<PatchCheck> CheckPatchAsync(LocalTargetBinding target, CancellationToken ct) => Task.FromResult(PatchCheck.Ok);

    public async Task PatchAsync(LocalTargetBinding target, LocalPatch patch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(patch);
        var path = PathOf(target);
        var root = File.Exists(path)
            ? JsonNode.Parse(await File.ReadAllTextAsync(path, ct), documentOptions: ReadOptions) as JsonObject ?? []
            : [];
        foreach (var key in patch.Remove)
        {
            Remove(root, key.Split(':'));
        }

        foreach (var value in patch.Set)
        {
            Set(root, value.Key.Split(':'), value.Value);
        }

        await File.WriteAllTextAsync(path, root.ToJsonString(WriteOptions) + Environment.NewLine, ct);
    }

    public Task EnsureGitIgnoredAsync(LocalTargetBinding target, CancellationToken ct) => Task.CompletedTask;

    private static string PathOf(LocalTargetBinding target) =>
        Path.Combine(Path.GetDirectoryName(target.ProjectPath) ?? ".", target.ResolvedFileName);

    private static void Flatten(JsonNode? node, string? prefix, List<LocalValue> values)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, child) in obj)
                {
                    Flatten(child, prefix is null ? name : $"{prefix}:{name}", values);
                }

                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    Flatten(array[i], $"{prefix}:{i}", values);
                }

                break;
            case JsonValue value when prefix is not null:
                values.Add(new LocalValue(prefix, value.TryGetValue<string>(out var text) ? text : value.ToJsonString()));
                break;
        }
    }

    private static void Set(JsonObject root, string[] path, string value)
    {
        var current = root;
        foreach (var segment in path[..^1])
        {
            if (current[segment] is not JsonObject child)
            {
                child = [];
                current[segment] = child;
            }

            current = child;
        }

        current[path[^1]] = value;
    }

    private static void Remove(JsonObject root, string[] path)
    {
        var current = root;
        foreach (var segment in path[..^1])
        {
            if (current[segment] is not JsonObject child)
            {
                return;
            }

            current = child;
        }

        current.Remove(path[^1]);
    }
}
