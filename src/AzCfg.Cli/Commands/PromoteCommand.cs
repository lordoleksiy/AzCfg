using System.Text.Json.Nodes;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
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
/// <c>--changed</c> and <c>--with-global</c> are a transfer (ADR 0018 amendment 2, B5): they add keys whose value differs and the global keys of
/// <c>FROM</c>; the edit is planned over the target's own export taken before the editor opens (with <c>--in</c>, at that moment), so changed keys
/// are updates, keys changed meanwhile are conflicts and a key removed in the editor is never deleted.
/// With <c>FROM</c> = <c>ENV@REMOTE</c> (and no <c>--in</c>) this is migration step 1 (App Settings into App Configuration): no editor, the settings
/// App Configuration does not hold yet are planned as they are (<see cref="IMigrationService.PlanCopyAsync"/>, Key Vault references as the same
/// reference) and applied like <c>push</c>; <c>--delete</c> is step 2: it plans removing the keys App
/// Configuration already holds from the app (<see cref="IMigrationService.PlanRemoveMigratedAsync"/>) and applies it with the usual confirmation (the app restarts).
/// <c>--plan [FILE]</c> makes a plan file of the transfer instead of applying it (<see cref="PlanFiles.EmitAsync"/>, ADR 0024).
/// Throws <see cref="InvalidOperationException"/> for an environment outside the profile.
/// </summary>
public sealed class PromoteCommand(
    IProjectService projects, ISyncService sync, IMigrationService migration, IUserStateStore state, IEnvironmentResolver resolver, IResourceDiscovery discovery, IAnsiConsole console, IEditorLauncher editor, IPlanFileService planFiles)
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

        if (settings.Plan.IsSet)
        {
            var plan = await planFiles.CreateTransferAsync(binding, from, to, new PromoteOptions(settings.Changed, settings.WithGlobal), settings.Key.Length == 0 ? null : settings.Key, ct);
            return await PlanFiles.EmitAsync(Console, plan, settings.Plan, settings.Json, settings.Yes, ct);
        }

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

        // Before the editor opens (a stale base can only add a conflict, never hide one).
        var transfer = settings.Changed || settings.WithGlobal;
        if (transfer && settings.In is not null)
        {
            CliWarning.Write(Console, settings.Json, "--in with --changed or --with-global reads the target's current state only when it is applied, so a key changed in the target after the file was prepared is not noticed. Make a plan file instead, which is checked against what it saw: azcfg promote FROM TO --changed --plan FILE, then azcfg push --in FILE.");
        }

        var baseJson = transfer && !(settings.In is null && settings.Json) ? await Sync.ExportJsonAsync(binding, to, ct) : null;
        var json = settings.In is { } file
            ? await File.ReadAllTextAsync(file, ct)
            : await Sync.ExportPromoteJsonAsync(binding, from, to, new PromoteOptions(settings.Changed, settings.WithGlobal), ct);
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
            : new PushSource.Promote(json, from.DisplayName) { BaseJson = baseJson };
        return await PushAsync(settings, binding, to, source, ct);
    }

    protected override Task<SyncPlan> PlanAsync(PromoteSettings settings, ProjectBinding binding, ConfigEnvironment env, PushSource source, CancellationToken ct) =>
        settings.Delete
            ? migration.PlanRemoveMigratedAsync(binding, from!, env, settings.Key.Length == 0 ? null : settings.Key, ct)
            : copy
                ? migration.PlanCopyAsync(binding, from!, env, settings.Key, settings.Global, ct)
                : base.PlanAsync(settings, binding, env, source, ct);

    /// <summary>
    /// Keeps the leaves (plain values and <c>{"@kv": ...}</c> objects) whose key path matches <paramref name="patterns"/>; no patterns keep everything.
    /// The root <c>@global</c> section is filtered as global keys (<c>global:K</c> patterns match them) and is not a key segment.
    /// </summary>
    private static string Filter(string json, IReadOnlyList<string> patterns)
    {
        if (patterns.Count == 0 || JsonNode.Parse(json) is not JsonObject root)
        {
            return json;
        }

        var result = Prune(root, "", patterns, ConfigScope.Service);
        if (root["@global"] is JsonObject global)
        {
            if (Prune(global, "", patterns, ConfigScope.Global) is { Count: > 0 } kept)
            {
                result["@global"] = kept;
            }
        }

        return result.ToJsonString(new() { WriteIndented = true });
    }

    private static JsonObject Prune(JsonObject node, string prefix, IReadOnlyList<string> patterns, ConfigScope scope)
    {
        var result = new JsonObject();
        foreach (var (name, child) in node.ToList())
        {
            if (prefix.Length == 0 && scope == ConfigScope.Service && name == "@global" && child is JsonObject)
            {
                continue;
            }

            var path = prefix.Length == 0 ? name : $"{prefix}:{name}";
            if (child is JsonObject obj && !obj.ContainsKey("@kv"))
            {
                var pruned = Prune(obj, path, patterns, scope);
                if (pruned.Count > 0)
                {
                    result[name] = pruned;
                }
            }
            else if (KeySelector.IsSelected(patterns, path, scope))
            {
                result[name] = child?.DeepClone();
            }
        }

        return result;
    }
}
