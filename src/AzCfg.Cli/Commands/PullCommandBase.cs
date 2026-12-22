using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Core.UseCases;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

/// <summary>
/// Pulls the requested environment (else the binding's active one, else <c>dev</c>) into the local targets.
/// An unbound project is bound to <c>--service</c> when given (no detection), else to the detected service. Prompts for service and
/// targets only when the project is not bound yet and neither <c>--json</c> nor <c>--yes</c> is set; otherwise an ambiguous project
/// is an error naming <c>--service</c>. The interactive wizard finally offers to save the binding as <c>azcfg.json</c> for the team
/// (<c>project.shared</c>, default no); <c>--yes</c>/<c>--json</c> never write it. A project with a shared <c>azcfg.json</c> is bound from
/// it without the wizard (Core); when the manifest switched the service, the human output says so (<c>config list --json</c> shows the
/// result). Human output lists warnings and ignored keys. A blocked pull exits with 1.
/// </summary>
public abstract class PullCommandBase<TSettings>(
    IProjectService projects,
    IProjectSettingsService projectSettings,
    ISyncService sync,
    IUserStateStore state,
    IEnvironmentResolver resolver,
    IAnsiConsole console) : EnvironmentCommandBase<TSettings>(projects, state, resolver, console) where TSettings : PullSettings
{
    private string? typedEnvironment;
    private bool unmanagedConfirmed;

    protected ISyncService Sync { get; } = sync;

    protected override async Task<ProjectBinding> GetBindingAsync(string repo, ProjectResolution resolution, TSettings settings, CancellationToken ct)
    {
        return resolution.Existing is { } existing
            ? Guard(existing, settings.Service)
            : await BindAsync(repo, resolution, settings.Service, !settings.Json && !settings.Yes, ct);
    }

    /// <summary>A bound project keeps its service: <c>--service</c> naming another one is an error (ADR 0014), the same one is a no-op.</summary>
    private static ProjectBinding Guard(ProjectBinding existing, string? requested)
    {
        ProjectServiceGuard.EnsureSameService(existing, requested);
        return existing;
    }

    public override async Task<int> ExecuteAsync(CommandContext context, TSettings settings, CancellationToken ct)
    {
        var (binding, env) = await ResolveAsync(settings, ct);

        var result = await PullAsync(binding, env, settings, ct);
        if (result is { BlockReason: PullBlockReason.UnmanagedLocalKeys } && !settings.Json)
        {
            if (!ConfirmUnmanaged(result))
            {
                Console.MarkupLine("Cancelled.");
                return 1;
            }

            unmanagedConfirmed = true;
            result = await PullAsync(binding, env, settings, ct);
        }

        if (settings.Json)
        {
            Console.Profile.Out.Writer.WriteLine(CliJson.Serialize(JsonResult(result, env)));
        }
        else if (result.Blocked)
        {
            RenderBlocked(result, env);
        }
        else
        {
            var table = new Table().AddColumns("Environment", "Values", "Secrets");
            table.AddRow(Markup.Escape(result.Environment), result.ValuesWritten.ToString(), result.SecretsWritten.ToString());
            Console.Write(table);
        }

        if (!settings.Json)
        {
            WarningsView.Render(Console, result.Warnings);
            if (result.Ignored.Count > 0)
            {
                Console.MarkupLineInterpolated($"{result.Ignored.Count} ignored key(s) kept local: {string.Join(", ", result.Ignored)}");
            }
        }

        return result.Blocked ? 1 : 0;
    }

    /// <summary>What <c>--json</c> writes for a pull result; <c>use</c> reports its own refusal shape for unmanaged local keys.</summary>
    protected virtual object JsonResult(PullResult result, ConfigEnvironment env) => result;

    /// <summary>Lists the unmanaged local keys a first pull would remove or change and asks (default no); the same prompt for <c>pull</c> and <c>use</c>.</summary>
    private bool ConfirmUnmanaged(PullResult result)
    {
        Console.MarkupLineInterpolated($"[yellow]{result.LocalChanges.Count} local key(s) are not managed by azcfg yet and would be removed or changed by this pull:[/]");
        result.LocalChanges.ToList().ForEach(k => Console.MarkupLineInterpolated($"  {k}"));
        return Console.Confirm("Continue?", false);
    }

    private void RenderBlocked(PullResult result, ConfigEnvironment env)
    {
        switch (result.BlockReason)
        {
            case PullBlockReason.TargetNotPatchable:
                Console.MarkupLineInterpolated($"[yellow]Pull blocked: the values file cannot be patched in place without losing content.[/] {result.BlockDetail}");
                Console.MarkupLine("Nothing was written. Fix the file (or bind another values target) and pull again.");
                break;
            case PullBlockReason.EnvironmentNotConfirmed:
                Console.MarkupLineInterpolated($"[yellow]Pull blocked:[/] {result.BlockDetail}");
                Console.MarkupLineInterpolated($"Re-run with --confirm {env.Name}.");
                break;
            case PullBlockReason.UnmanagedLocalKeys:
                Console.MarkupLine("[yellow]Pull blocked: local keys azcfg never wrote would be removed or changed.[/]");
                result.LocalChanges.ToList().ForEach(k => Console.MarkupLineInterpolated($"  {k}"));
                Console.MarkupLine("Re-run with [bold]--yes[/] or [bold]--force[/] to continue.");
                break;
            default:
                Console.MarkupLine("[yellow]Pull blocked: local changes would be lost.[/]");
                result.LocalChanges.ToList().ForEach(k => Console.MarkupLineInterpolated($"  {k}"));
                Console.MarkupLine("Re-run with [bold]--force[/] to overwrite them.");
                break;
        }
    }

    /// <summary>
    /// The typed environment name passed to Core (<see cref="PullOptions.ConfirmedEnvironment"/>): <c>--confirm</c>, else — only for a
    /// protected environment pulled into a tracked <c>appsettings*.json</c> (ADR 0017 D5) — a prompt; <c>--json</c> never prompts, so
    /// Core returns a blocked result.
    /// </summary>
    protected virtual string? ConfirmedEnvironment(ProjectBinding binding, ConfigEnvironment env, TSettings settings)
    {
        if (settings.Confirm is not null || settings.Json || !env.IsProtected || binding.ValuesTarget.Kind != LocalTargetKind.AppSettings)
        {
            return settings.Confirm;
        }

        var file = binding.ValuesTarget.ResolvedFileName;
        Console.MarkupLineInterpolated($"[yellow]Values of protected environment {env.Name} will be written to the git-tracked {file}.[/]");
        return Console.Prompt(new TextPrompt<string>($"Type [bold]{Markup.Escape(env.Name)}[/] to continue:"));
    }

    /// <summary>The Core options of this run; the typed environment name is asked once, <c>--yes</c> or a confirmed prompt allows unmanaged local keys.</summary>
    protected PullOptions PullOptionsFor(ProjectBinding binding, ConfigEnvironment env, TSettings settings) =>
        new(settings.Force, typedEnvironment ??= ConfirmedEnvironment(binding, env, settings), settings.Yes || unmanagedConfirmed);

    /// <summary>Runs the pull itself; a derived command overrides it to pull a subset of the keys.</summary>
    protected virtual async Task<PullResult> PullAsync(ProjectBinding binding, ConfigEnvironment env, TSettings settings, CancellationToken ct)
    {
        var options = PullOptionsFor(binding, env, settings);
        return settings.Json
            ? await Sync.PullAsync(binding, env, options, null, ct)
            : await Console.Status().StartAsync($"Pulling {env.Name}...", status =>
                Sync.PullAsync(binding, env, options, new Progress<SyncProgress>(p => status.Status($"{p.Stage} {p.Done}/{p.Total}")), ct));
    }

    private async Task<ProjectBinding> BindAsync(string repo, ProjectResolution resolution, string? requested, bool interactive, CancellationToken ct)
    {
        var candidates = resolution.Candidates;
        var service = requested ?? (candidates.Count, resolution.IsConfident, interactive) switch
        {
            (0, _, _) => throw new InvalidOperationException("No service keys were found in the App Configuration store for this project; pass --service <name>."),
            (_, true, _) => candidates[0],
            (_, _, true) => Console.Prompt(new SelectionPrompt<string>().Title("Service:").AddChoices(candidates)),
            (1, _, _) => throw new InvalidOperationException($"The only service in the App Configuration store ({candidates[0]}) does not match this project; pass --service <name> or run interactively."),
            _ => throw new InvalidOperationException($"Several services match this project ({string.Join(", ", candidates)}); pass --service <name> or run interactively."),
        };

        var safe = resolution.TargetOptions.Where(o => o.IsSafeForSecrets).Select(o => o.Target).ToList();
        if (safe.Count == 0)
        {
            throw new InvalidOperationException("No local target is safe for secrets (use user-secrets or a git-ignored file).");
        }

        var (values, secrets) = interactive
            ? (Choose("Local target for values:", resolution.TargetOptions.Select(o => o.Target)), Choose("Local target for secrets:", safe))
            : (safe[0], safe[0]);
        var binding = await Projects.BindAsync(repo, service, values, secrets, ct);
        if (interactive && Console.Confirm("Save as azcfg.json for the team (service and targets, no values)?", false))
        {
            // Sharing is optional: a failure (e.g. a target outside the project folder, an unwritable file) never stops the pull.
            try
            {
                var shared = await projectSettings.SetAsync(repo, ProjectSettingKeys.Shared, "true", ct);
                Console.MarkupLineInterpolated($"Saved {shared.Source}. {shared.Hint}");
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Console.MarkupLineInterpolated($"[yellow]Could not save azcfg.json: {CliErrors.Describe(e)}[/] Retry later with 'azcfg config set project.shared true'.");
            }
        }

        return binding;
    }

    private LocalTargetBinding Choose(string title, IEnumerable<LocalTargetBinding> options) =>
        Console.Prompt(new SelectionPrompt<LocalTargetBinding>().Title(title).AddChoices(options).UseConverter(t => Markup.Escape($"{t.Kind} ({t.ProjectPath})")));
}
