using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Core.UseCases;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

/// <summary>Plans a <see cref="PushSource"/> and applies it with the confirmations described on <see cref="PushCommand"/>.</summary>
public abstract class PushCommandBase<TSettings>(IProjectService projects, ISyncService sync, IUserStateStore state, IEnvironmentResolver resolver, IResourceDiscovery discovery, IAnsiConsole console)
    : EnvironmentCommandBase<TSettings>(projects, state, resolver, console) where TSettings : PushSettings
{
    protected ISyncService Sync { get; } = sync;

    protected IResourceDiscovery Discovery { get; } = discovery;

    /// <summary>Plans <paramref name="source"/>; a derived command overrides it to restrict or prepare the plan (<c>--key</c>).</summary>
    protected virtual Task<SyncPlan> PlanAsync(TSettings settings, ProjectBinding binding, ConfigEnvironment env, PushSource source, CancellationToken ct) =>
        Sync.PlanPushAsync(binding, env, source, ct);

    protected async Task<int> PushAsync(TSettings settings, ProjectBinding binding, ConfigEnvironment env, PushSource source, CancellationToken ct)
    {
        var plan = await PlanAsync(settings, binding, env, source, ct);

        if (plan.Conflicts.Count > 0)
        {
            return Refuse(settings, plan);
        }

        if (DuplicateBlocked(plan))
        {
            return Refuse(settings, plan, "[red]Push refused: a key is in both local targets; keep one copy before pushing it.[/]");
        }

        if (plan.Changes.Count == 0)
        {
            var exit = Report(settings, new ApplyResult(0, []), "No changes.");
            if (!settings.Json)
            {
                WarningsView.Render(Console, plan.Warnings);
                PlanView.RenderLocalOnly(Console, plan);
                WarnIfNothingPulled(binding, source);
            }

            return exit;
        }

        if (plan.RequiresVaultChoice)
        {
            if (settings.Json || settings.Yes)
            {
                throw new InvalidOperationException("A Key Vault must be chosen for new secrets; run interactively without --json/--yes.");
            }

            var vault = Console.Prompt(new SelectionPrompt<AzureResource>().Title("Key Vault for new secrets:").AddChoices(await Discovery.FindKeyVaultsAsync(ct)).UseConverter(v => Markup.Escape(v.Name)));
            binding = binding with { VaultByEnvironment = new Dictionary<string, Uri>(binding.VaultByEnvironment) { [env.Name] = vault.Endpoint } };
            await State.SaveBindingAsync(binding, ct);
            plan = await PlanAsync(settings, binding, env, source, ct);
        }

        var outcome = ApplyConfirmation.Ask(Console, settings, plan, () =>
        {
            if (!settings.Json)
            {
                PlanView.Render(Console, plan);
                WarnIfNothingPulled(binding, source);
            }
        });
        if (outcome.Refusal is { } refusal)
        {
            return Refuse(settings, plan, refusal);
        }

        if (outcome.Options is not { } applyOptions)
        {
            return 1;
        }

        var result = await Sync.ApplyAsync(plan, applyOptions, ct);
        return Report(settings, result, $"Applied {result.Applied} change(s).");
    }

    private void WarnIfNothingPulled(ProjectBinding binding, PushSource source)
    {
        if (source is PushSource.LocalFiles)
        {
            WarningsView.RenderNoActiveEnvironment(Console, binding);
        }
    }

    private static bool DuplicateBlocked(SyncPlan plan) =>
        ApplyGuard.Check(plan, new ApplyOptions(plan.Environment.Name, true)).Contains(ApplyBlocker.DuplicateLocalKey);

    private int Refuse(TSettings settings, SyncPlan plan, string message = "[red]Push refused: resolve the conflicts first.[/]")
    {
        if (settings.Json)
        {
            Console.Profile.Out.Writer.WriteLine(CliJson.SerializeMasked(plan));
        }
        else
        {
            PlanView.Render(Console, plan);
            Console.MarkupLine(message);
        }

        return 1;
    }

    private int Report(TSettings settings, ApplyResult result, string message) => ApplyReport.Write(Console, settings.Json, result, message);
}
