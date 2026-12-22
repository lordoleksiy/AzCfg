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

            var vault = Console.Prompt(new SelectionPrompt<AzureResource>().Title("Key Vault for new secrets:").AddChoices(await discovery.FindKeyVaultsAsync(ct)).UseConverter(v => Markup.Escape(v.Name)));
            binding = binding with { VaultByEnvironment = new Dictionary<string, Uri>(binding.VaultByEnvironment) { [env.Name] = vault.Endpoint } };
            await State.SaveBindingAsync(binding, ct);
            plan = await PlanAsync(settings, binding, env, source, ct);
        }

        // ADR 0018 amendment 1, A2: an existing secret is never overwritten silently; --yes and --json need the explicit flag.
        var existing = ExistingSecretBlocked(plan);
        if (existing && !settings.OverwriteSecrets && (settings.Json || settings.Yes))
        {
            return Refuse(settings, plan, $"[red]Push refused: Key Vault secret(s) of {Markup.Escape(string.Join(", ", ApplyGuard.ExistingSecretKeys(plan).Order(StringComparer.Ordinal)))} already exist or could not be checked; pass --overwrite-secrets to write a new version of them.[/]");
        }

        if (!settings.Json)
        {
            PlanView.Render(Console, plan);
            WarnIfNothingPulled(binding, source);
        }

        var overwrite = settings.OverwriteSecrets;
        if (existing && !overwrite)
        {
            overwrite = Console.Confirm("[yellow]Existing Key Vault secrets (or secrets that could not be checked) will get a new version.[/] Overwrite them?", false);
            if (!overwrite)
            {
                return Cancel();
            }
        }

        var confirmed = settings.Confirm;
        if (env.IsProtected)
        {
            confirmed ??= settings.Json
                ? throw new InvalidOperationException($"'{env.Name}' is protected; pass --confirm {env.Name}.")
                : Console.Prompt(new TextPrompt<string>($"Type [bold]{Markup.Escape(env.Name)}[/] to apply:"));
        }
        else if (!Confirm(settings, "Apply these changes?"))
        {
            return Cancel();
        }

        var global = plan.TouchesGlobal && Confirm(settings, "[yellow]Global keys are shared by every service.[/] Apply them?");
        if (plan.TouchesGlobal && !global)
        {
            return Cancel();
        }

        var result = await Sync.ApplyAsync(plan, new ApplyOptions(confirmed, global, overwrite), ct);
        return Report(settings, result, $"Applied {result.Applied} change(s).");
    }

    private void WarnIfNothingPulled(ProjectBinding binding, PushSource source)
    {
        if (source is PushSource.LocalFiles)
        {
            WarningsView.RenderNoActiveEnvironment(Console, binding);
        }
    }

    private bool Confirm(TSettings settings, string question) =>
        settings.Yes || (settings.Json ? throw new InvalidOperationException("--json requires --yes to confirm.") : Console.Confirm(question, false));

    private int Cancel()
    {
        Console.MarkupLine("Cancelled.");
        return 1;
    }

    private static bool ExistingSecretBlocked(SyncPlan plan) =>
        ApplyGuard.Check(plan, new ApplyOptions(plan.Environment.Name, true)).Contains(ApplyBlocker.ExistingSecretNotConfirmed);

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

    private int Report(TSettings settings, ApplyResult result, string message)
    {
        if (settings.Json)
        {
            Console.Profile.Out.Writer.WriteLine(CliJson.Serialize(result));
        }
        else
        {
            Console.MarkupLine(message);
            result.Failed.ToList().ForEach(k => Console.MarkupLineInterpolated($"[red]Failed:[/] {k}"));
        }

        return result.Failed.Count > 0 ? 1 : 0;
    }
}
