using AzCfg.Core.Abstractions;
using AzCfg.Core.Health;
using AzCfg.Core.Map;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;
using AzCfg.Core.UseCases;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

/// <summary>
/// Compares two sides: no args = local and the active environment, <c>&lt;env&gt;</c> = local and that environment,
/// <c>&lt;a&gt; &lt;b&gt;</c> = two environments (either may be <c>local</c>). <c>--missing --all</c> lists keys absent from some environments
/// and exits 1 when there are any. A side may be <c>env@remote</c> (or <c>--remote</c> with one environment) for an App Service / Function App;
/// <c>diff dev@app dev</c> (a remote and its own App Configuration environment) shows the migration classification (<see cref="IMigrationService"/>, <see cref="MigrationView"/>). <c>--services</c> shows every service of the
/// stores without needing a bound project (<see cref="IEnvironmentMapService"/>, <see cref="MapView"/>). Plain values are shown, secrets only as same/different, never their values.
/// </summary>
public sealed class DiffCommand(IProjectService projects, ISyncService sync, IConfigComparisonService comparison, IUserStateStore state, IEnvironmentResolver resolver, IMigrationService migration, IEnvironmentMapService map, IAnsiConsole console)
    : AsyncCommand<DiffSettings>
{
    private const string LocalWord = "local";

    public override async Task<int> ExecuteAsync(CommandContext context, DiffSettings settings, CancellationToken ct)
    {
        var profile = await state.LoadProfileAsync(ct) ?? throw new InvalidOperationException("No profile found. Run 'azcfg init' first.");
        if (settings.Services.IsSet)
        {
            return await ServicesAsync(resolver.Resolve(profile), settings, ct);
        }

        var repo = Path.GetFullPath(settings.Project);
        var resolution = await projects.ResolveAsync(repo, ct);
        ManifestNoticeView.Render(console, resolution, settings.Json);
        var binding = resolution.Existing ?? throw new InvalidOperationException("This project is not bound yet. Run 'azcfg pull' first.");
        var environments = resolver.Resolve(profile);

        return settings.Missing ? await MissingAsync(binding, environments, settings, ct) : await CompareAsync(binding, environments, settings, ct);
    }

    private async Task<int> CompareAsync(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, DiffSettings settings, CancellationToken ct)
    {
        if (settings.Remote is not null && settings.Left is not null && settings.Right is not null)
        {
            throw new InvalidOperationException("--remote applies to one environment; name the remote per side instead (e.g. 'azcfg diff dev@app dev').");
        }

        if (MigrationSides(settings, environments) is { } sides)
        {
            return await MigrateAsync(binding, sides.Environment, sides.Remote, settings, ct);
        }

        var (left, right) = (settings.Left, settings.Right) switch
        {
            (null, _) => (Local(), Side(binding, environments, settings.Env ?? binding.ActiveEnvironment ?? "dev", settings.Remote)),
            (var l, null) => (Local(), Side(binding, environments, l, settings.Remote)),
            (var l, var r) => (Side(binding, environments, l, null), Side(binding, environments, r, null)),
        };

        if (left is CompareSide.Local && right is CompareSide.Local)
        {
            throw new InvalidOperationException("Cannot compare local with local: name an environment (e.g. 'azcfg diff prod').");
        }

        var result = settings.SecretValues
            ? await comparison.CompareAsync(binding, left, right, new CompareOptions(SecretValues: true), ct)
            : await comparison.CompareAsync(binding, left, right, ct);
        // Names equal but secret values different or unreadable is a difference worth listing.
        var shown = settings.Same ? result.Items : [.. result.Items.Where(i => i.Kind != ComparisonKind.Same || i.SecretValues is SecretValueComparison.Different or SecretValueComparison.Unreadable)];
        var report = result with { Items = shown };

        if (settings.Json)
        {
            console.Profile.Out.Writer.WriteLine(CliJson.SerializeMasked(report));
            return 0;
        }

        DiffView.Render(console, Name(left), Name(right), report, settings.Same ? 0 : result.Items.Count - shown.Count);
        return 0;
    }

    private async Task<int> MissingAsync(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, DiffSettings settings, CancellationToken ct)
    {
        var configs = new List<RemoteConfig>();
        foreach (var env in environments)
        {
            var config = await sync.ReadRemoteConfigAsync(binding, env, ct);
            configs.Add(config with { Entries = [.. config.Entries.Where(e => !IgnoreRules.IsIgnored(binding.Ignore, e.Key, e.Scope))] });
        }

        var missing = MissingKeysReport.Compute(configs);
        if (settings.Json)
        {
            console.Profile.Out.Writer.WriteLine(CliJson.Serialize(missing));
        }
        else
        {
            DiffView.RenderMissing(console, [.. environments.Select(e => e.Name)], missing);
        }

        return missing.Count == 0 ? 0 : 1;
    }

    private async Task<int> ServicesAsync(IReadOnlyList<ConfigEnvironment> environments, DiffSettings settings, CancellationToken ct)
    {
        var names = settings.ServiceNames;
        var result = await map.GetAsync(environments, new EnvironmentMapOptions(names, Secrets: names is null), ct);
        var unreadable = result.Columns.Where(c => !c.IsLocal && c.Access != EnvironmentAccess.Ok).Select(c => c.Name).ToList();
        var allFailed = unreadable.Count == environments.Count;
        if (!allFailed && names?.Where(n => !result.Services.Any(s => s.Name.Equals(n, StringComparison.OrdinalIgnoreCase))).ToList() is { Count: > 0 } unknown)
        {
            throw new InvalidOperationException($"No keys found for service {string.Join(", ", unknown.Select(n => $"'{n}'"))}"
                + (unreadable.Count > 0 ? $" (not read: {string.Join(", ", unreadable)})." : "."));
        }

        var shown = MapView.Shown(result, settings.Same);
        if (settings.Json)
        {
            console.Profile.Out.Writer.WriteLine(CliJson.Serialize(shown));
        }
        else
        {
            MapView.Render(console, shown, result.Services.Sum(s => s.Rows.Count));
        }

        return allFailed ? 1 : 0;
    }

    private static CompareSide Local() => new CompareSide.Local();

    private static CompareSide Side(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, string text, string? remoteOption)
    {
        var (name, remote) = RemoteResolver.SplitSide(text);
        if (name.Equals(LocalWord, StringComparison.OrdinalIgnoreCase))
        {
            return Local();
        }

        return new CompareSide.Environment(RemoteResolver.Resolve(Find(environments, name), binding, remote ?? remoteOption));
    }

    private static ConfigEnvironment Find(IReadOnlyList<ConfigEnvironment> environments, string name) =>
        environments.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Environment '{name}' is not in the profile.");

    /// <summary>The plain environment and the remote name when the two arguments are <c>env@remote</c> and the same <c>env</c> (either order); else <c>null</c>.</summary>
    private static (ConfigEnvironment Environment, string Remote)? MigrationSides(DiffSettings settings, IReadOnlyList<ConfigEnvironment> environments)
    {
        if (settings.Left is not { } l || settings.Right is not { } r)
        {
            return null;
        }

        var (left, right) = (RemoteResolver.SplitSide(l), RemoteResolver.SplitSide(r));
        var (app, plain) = (left.Remote, right.Remote) switch
        {
            (not null, null) => (left, right),
            (null, not null) => (right, left),
            _ => default,
        };
        if (app.Remote is not { } remote || !string.Equals(app.Environment, plain.Environment, StringComparison.OrdinalIgnoreCase)
            || app.Environment.Equals(LocalWord, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return (Find(environments, plain.Environment), remote);
    }

    private async Task<int> MigrateAsync(ProjectBinding binding, ConfigEnvironment env, string remote, DiffSettings settings, CancellationToken ct)
    {
        _ = RemoteResolver.Resolve(env, binding, remote); // an unbound remote or missing location is the normal command error naming the fix
        var proposal = await migration.ProposeAsync([binding], env, ct);
        if (settings.Json)
        {
            console.Profile.Out.Writer.WriteLine(CliJson.SerializeMasked(proposal));
        }
        else
        {
            MigrationView.Render(console, $"{env.Name}@{remote}", proposal);
        }

        return 0;
    }

    private static string Name(CompareSide side) => side is CompareSide.Environment e ? e.Env.DisplayName : LocalWord;
}
