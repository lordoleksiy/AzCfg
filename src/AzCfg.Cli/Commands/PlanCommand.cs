using AzCfg.Core.Abstractions;
using AzCfg.Core.Mapping;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using AzCfg.Core.UseCases;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

/// <summary>
/// Shows the changes, conflicts and warnings of pushing the local files to <c>--env</c> (else the active environment, else <c>dev</c>);
/// upsert by default, <c>--delete</c> also plans remote deletes. Warnings are shown even without changes. Needs a bound project; always exits 0. <c>--in FILE</c> checks a plan file instead; it exits 1 unless every selected row can be applied.
/// </summary>
public sealed class PlanCommand(IProjectService projects, ISyncService sync, IUserStateStore state, IEnvironmentResolver resolver, IAnsiConsole console, IPlanFileService planFiles)
    : EnvironmentCommandBase<PlanSettings>(projects, state, resolver, console)
{
    public override async Task<int> ExecuteAsync(CommandContext context, PlanSettings settings, CancellationToken ct)
    {
        if (settings.In is { } path)
        {
            return await CheckFileAsync(settings, await PlanFiles.ReadAsync(Path.GetFullPath(path), ct), ct);
        }

        var (binding, env) = await ResolveAsync(settings, ct);
        var plan = KeyFilter.Restrict(await sync.PlanPushAsync(binding, env, new PushSource.LocalFiles(settings.Delete, IncludeLocalOnly: settings.Key.Length == 0 ? null : settings.Key, DeleteGlobal: settings.Key.Length == 0 ? null : settings.Key, KeepPlain: settings.Plain.Length == 0 ? null : settings.Plain), ct), settings.Key);

        if (settings.Json)
        {
            Console.Profile.Out.Writer.WriteLine(CliJson.SerializeMasked(plan));
            return 0;
        }

        if (plan.Changes.Count == 0 && plan.Conflicts.Count == 0)
        {
            Console.MarkupLine("No changes.");
        }

        PlanView.Render(Console, plan);
        WarningsView.RenderNoActiveEnvironment(Console, binding);
        return 0;
    }

    /// <summary><c>plan --in FILE</c> (ADR 0024 D6): the file compared with Azure now, never written; exit 1 unless every selected row can be applied.</summary>
    private async Task<int> CheckFileAsync(PlanSettings settings, PlanFile file, CancellationToken ct)
    {
        var context = await ResolveForPlanFileAsync(settings, file, ct);
        IReadOnlySet<ScopedKey>? selected = settings.Key.Length == 0
            ? null
            : file.Changes.Where(r => KeySelector.IsSelected(settings.Key, r.Key, r.Scope)).Select(r => r.Id).ToHashSet();
        if (selected is { Count: 0 })
        {
            throw new InvalidOperationException("--key matches no row of the plan file.");
        }

        var check = await planFiles.CheckAsync(context.Binding, context.Environments, file, null, ct);
        if (selected is not null)
        {
            check = check with { Rows = PlanCheckView.Selected(check, selected) };
        }

        if (settings.Json)
        {
            Console.Profile.Out.Writer.WriteLine(CliJson.SerializeMasked(check));
        }
        else
        {
            PlanCheckView.Render(Console, check);
        }

        return check.CanApply ? 0 : 1;
    }
}
