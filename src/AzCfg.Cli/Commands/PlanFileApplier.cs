using AzCfg.Core.Abstractions;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using Spectre.Console;

namespace AzCfg.Cli.Commands;

/// <summary>
/// <c>push --in FILE</c> (ADR 0024 D4, D6): checks the file against Azure now, asks for the values it lacks (hidden for a sensitive row), offers the
/// vault choice, shows the plan and asks the confirmations of <c>push</c>, then applies. <c>--json</c> and <c>--yes</c> never ask: a missing value
/// or an unknown vault refuses. Any selected row that is not ready or unchanged refuses the push and nothing is written.
/// </summary>
public sealed class PlanFileApplier(IPlanFileService plans, IUserStateStore state, IResourceDiscovery discovery, IAnsiConsole console)
{
    public async Task<int> RunAsync(PlanFileContext context, PlanFile file, PushFilesSettings settings, CancellationToken ct)
    {
        var binding = context.Binding;
        var selected = Select(file, settings.Key);
        var interactive = !settings.Json && !settings.Yes && console.Profile.Capabilities.Interactive;
        var inputs = new Dictionary<ScopedKey, PlanInput>();

        var check = await plans.CheckAsync(binding, context.Environments, file, inputs, ct);
        if (interactive && PlanCheckView.Selected(check, selected).Any(r => r.Reason == PlanReason.VaultUnknown))
        {
            var vault = console.Prompt(new SelectionPrompt<AzureResource>().Title("Key Vault for new secrets:").AddChoices(await discovery.FindKeyVaultsAsync(ct)).UseConverter(v => Markup.Escape(v.Name)));
            binding = binding with { VaultByEnvironment = new Dictionary<string, Uri>(binding.VaultByEnvironment) { [context.Target.Name] = vault.Endpoint } };
            await state.SaveBindingAsync(binding, ct);
            check = await plans.CheckAsync(binding, context.Environments, file, inputs, ct);
        }

        var missing = PlanCheckView.Selected(check, selected).Where(r => r.Status == PlanStatus.RequiresInput).ToList();
        if (missing.Count > 0)
        {
            if (!interactive)
            {
                throw new InvalidOperationException($"Push refused, nothing was written: a value is needed for {Keys(missing)}. Run 'azcfg push --in FILE' in a terminal without --yes and --json to type them (a secret is typed hidden), or turn each row into a reference to an existing secret ('azcfg edit --secret KEY=NAME --plan'); select the other rows with --key.");
            }

            foreach (var row in missing)
            {
                inputs[row.Id] = Ask(row, settings.Plain);
            }

            check = await plans.CheckAsync(binding, context.Environments, file, inputs, ct);
        }

        if (!PlanCheckView.CanApply(check, selected))
        {
            var blocked = PlanCheckView.Selected(check, selected).Where(r => r.Status is not (PlanStatus.Ready or PlanStatus.NoChange)).ToList();
            return Refuse(settings, check, selected, $"Push refused, nothing was written: {Keys(blocked)} cannot be applied. Select the others with --key, or fix these first.");
        }

        var plan = KeyFilter.Restrict(check.Plan, settings.Key);
        if (plan.Changes.Count == 0)
        {
            return ApplyReport.Write(console, settings.Json, new ApplyResult(0, []), "No changes.");
        }

        var outcome = ApplyConfirmation.Ask(console, settings, plan, () =>
        {
            if (!settings.Json)
            {
                PlanView.Render(console, plan);
            }
        });
        if (outcome.Refusal is { } refusal)
        {
            return Refuse(settings, check, selected, refusal);
        }

        if (outcome.Options is not { } options)
        {
            return 1;
        }

        var applied = await plans.ApplyAsync(binding, context.Environments, file, selected, inputs, options, ct);
        if (applied.Result is not { } result)
        {
            return Refuse(settings, applied.Check, selected, "Push refused, nothing was written: a row changed since it was checked a moment ago.");
        }

        return ApplyReport.Write(console, settings.Json, result, $"Applied {result.Applied} change(s).");
    }

    private int Refuse(PushFilesSettings settings, PlanCheck check, IReadOnlySet<ScopedKey>? selected, string message)
    {
        if (settings.Json)
        {
            console.Profile.Out.Writer.WriteLine(CliJson.SerializeMasked(check));
            return 1;
        }

        PlanCheckView.Render(console, check, selected);
        foreach (var row in PlanCheckView.Selected(check, selected).Where(r => r.Status is not (PlanStatus.Ready or PlanStatus.NoChange)))
        {
            console.MarkupLineInterpolated($"[red]{row.Key}[/]: {PlanCheckView.Advice(row)}");
        }

        console.MarkupLine(message.StartsWith("[red]", StringComparison.Ordinal) ? message : $"[red]{Markup.Escape(message)}[/]");
        return 1;
    }

    /// <summary>Asks for the value of one row: hidden and said to be a Key Vault secret when it is sensitive and not kept plain.</summary>
    private PlanInput Ask(PlanCheckRow row, IReadOnlyList<string> plain)
    {
        var keepPlain = row.CanKeepPlain && plain.Count > 0 && KeySelector.IsSelected(plain, row.Key, row.Scope);
        var secret = row.Sensitive && !keepPlain;
        var vault = row.Vault ?? "the Key Vault of this environment";
        var label = secret
            ? $"Value for [bold]{Markup.Escape(row.Key)}[/] (hidden; written as Key Vault secret [bold]{Markup.Escape(row.SecretName ?? "?")}[/] in [bold]{Markup.Escape(vault)}[/]):"
            : $"Value for [bold]{Markup.Escape(row.Key)}[/] (plain setting, visible):";
        var prompt = new TextPrompt<string>(label);
        if (secret)
        {
            prompt = prompt.Secret();
        }

        return new PlanInput.Value(new SecretString(console.Prompt(prompt)), keepPlain);
    }

    private static IReadOnlySet<ScopedKey>? Select(PlanFile file, IReadOnlyList<string> patterns)
    {
        if (patterns.Count == 0)
        {
            return null;
        }

        var selected = file.Changes.Where(r => KeySelector.IsSelected(patterns, r.Key, r.Scope)).Select(r => r.Id).ToHashSet();
        return selected.Count == 0 ? throw new InvalidOperationException("--key matches no row of the plan file.") : selected;
    }

    private static string Keys(IEnumerable<PlanCheckRow> rows) =>
        string.Join(", ", rows.Select(r => r.Scope == ConfigScope.Global ? $"global:{r.Key}" : r.Key));
}
