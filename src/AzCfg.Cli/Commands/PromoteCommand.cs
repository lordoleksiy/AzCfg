using System.Text.Json.Nodes;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;
using AzCfg.Core.UseCases;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

/// <summary>
/// Opens the service keys present in <c>FROM</c> but missing in <c>TO</c> as JSON in the editor (secrets as <c>{"@kv": name}</c>, never values), then plans and applies
/// the edit into <c>TO</c> like <c>push</c>. No new keys means "No new keys." (exit 0). <c>--json</c> only prints the export; <c>--in</c> skips export and editor.
/// <c>--key</c> limits the keys; <c>--global</c> puts them in the global scope (still needs the global confirmation).
/// With <c>FROM</c> = <c>ENV@REMOTE</c> (and no <c>--in</c>) this is migration step 1 (App Settings into App Configuration): no editor, the settings
/// App Configuration does not hold yet are planned as they are (<see cref="IMigrationService.PlanCopyAsync"/>, Key Vault references as the same
/// reference) and applied like <c>push</c>; <c>--delete</c> is step 2: it plans removing the keys App
/// Configuration already holds from the app (<see cref="IMigrationService.PlanRemoveMigratedAsync"/>) and applies it with the usual confirmation (the app restarts).
/// Throws <see cref="InvalidOperationException"/> for an environment outside the profile.
/// </summary>
public sealed class PromoteCommand(
    IProjectService projects, ISyncService sync, IMigrationService migration, IUserStateStore state, IEnvironmentResolver resolver, IResourceDiscovery discovery, IAnsiConsole console, IEditorLauncher editor)
    : PushCommandBase<PromoteSettings>(projects, sync, state, resolver, discovery, console)
{
    private ConfigEnvironment? from;
    private bool copy;

    protected override string? RequestedEnv(PromoteSettings settings) => settings.To;

    public override async Task<int> ExecuteAsync(CommandContext context, PromoteSettings settings, CancellationToken ct)
    {
        if (settings.Remote is not null)
        {
            throw new InvalidOperationException("promote takes the remote in its arguments: 'azcfg promote <ENV>@<REMOTE> <ENV>'.");
        }

        var (binding, to) = await ResolveAsync(settings, ct);
        var (fromName, fromRemote) = RemoteResolver.SplitSide(settings.From);
        from = RemoteResolver.Resolve(await FindEnvironmentAsync(fromName, ct), binding, fromRemote);

        if (settings.Delete)
        {
            if (from.Remote is null || to.Remote is not null)
            {
                throw new InvalidOperationException("--delete removes migrated keys from an app: use 'azcfg promote <ENV>@<REMOTE> <ENV> --delete'.");
            }

            return await PushAsync(settings, binding, to, new PushSource.Promote("{}", from.DisplayName), ct);
        }

        if (from.Remote is not null && settings.In is null)
        {
            // Migration step 1 (ADR 0014, amendment 3): copied as they are, Key Vault references as the same reference; no editor.
            copy = true;
            return await PushAsync(settings, binding, to, new PushSource.Promote("{}", from.DisplayName), ct);
        }

        var json = settings.In is { } file ? await File.ReadAllTextAsync(file, ct) : await Sync.ExportPromoteJsonAsync(binding, from, to, ct);
        json = Filter(json, settings.Key);

        if (settings.In is null)
        {
            if (settings.Json)
            {
                Console.Profile.Out.Writer.WriteLine(json);
                return 0;
            }

            if (JsonNode.Parse(json) is JsonObject { Count: 0 })
            {
                Console.MarkupLine("No new keys.");
                return 0;
            }

            json = await editor.EditTextAsync(json, ct);
        }

        PushSource source = settings.Global
            ? new PushSource.EditedJson(new JsonObject { ["@global"] = JsonNode.Parse(json) }.ToJsonString(), BaseJson: "{}")
            : new PushSource.Promote(json, from.DisplayName);
        return await PushAsync(settings, binding, to, source, ct);
    }

    protected override Task<SyncPlan> PlanAsync(PromoteSettings settings, ProjectBinding binding, ConfigEnvironment env, PushSource source, CancellationToken ct) =>
        settings.Delete
            ? migration.PlanRemoveMigratedAsync(binding, from!, env, settings.Key.Length == 0 ? null : settings.Key, ct)
            : copy
                ? migration.PlanCopyAsync(binding, from!, env, settings.Key, settings.Global, ct)
                : base.PlanAsync(settings, binding, env, source, ct);

    /// <summary>Keeps the leaves (plain values and <c>{"@kv": ...}</c> objects) whose key path matches <paramref name="patterns"/>; no patterns keep everything.</summary>
    private static string Filter(string json, IReadOnlyList<string> patterns)
    {
        if (patterns.Count == 0 || JsonNode.Parse(json) is not JsonObject root)
        {
            return json;
        }

        return Prune(root, "", patterns).ToJsonString(new() { WriteIndented = true });
    }

    private static JsonObject Prune(JsonObject node, string prefix, IReadOnlyList<string> patterns)
    {
        var result = new JsonObject();
        foreach (var (name, child) in node.ToList())
        {
            var path = prefix.Length == 0 ? name : $"{prefix}:{name}";
            if (child is JsonObject obj && !obj.ContainsKey("@kv"))
            {
                var pruned = Prune(obj, path, patterns);
                if (pruned.Count > 0)
                {
                    result[name] = pruned;
                }
            }
            else if (KeySelector.IsSelected(patterns, path, ConfigScope.Service))
            {
                result[name] = child?.DeepClone();
            }
        }

        return result;
    }
}
