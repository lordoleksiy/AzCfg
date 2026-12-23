using AzCfg.Core.Sync;
using Spectre.Console;

namespace AzCfg.Cli.Commands;

/// <summary>
/// The confirmations that precede every apply of a <see cref="SyncPlan"/> (ADR 0018 amendment 1, ADR 0008): existing secrets
/// (<c>--overwrite-secrets</c>), the protected environment's name, the global scope, and the plain "Apply these changes?".
/// <c>--json</c> and <c>--yes</c> never ask: what they cannot confirm is refused (<see cref="Outcome.Refusal"/>) or throws.
/// Shared by <c>push</c>, <c>edit</c>, <c>promote</c> and <c>push --in</c>.
/// </summary>
public static class ApplyConfirmation
{
    /// <summary><see cref="Options"/> = what to apply with; <see cref="Refusal"/> = a markup message (nothing is to be applied); neither = the person said no.</summary>
    public sealed record Outcome(ApplyOptions? Options, string? Refusal = null);

    /// <param name="console">Where questions are asked.</param>
    /// <param name="settings">The flags given.</param>
    /// <param name="plan">What is going to be applied.</param>
    /// <param name="show">Shows the plan; called once, after the check for refusals and before the first question.</param>
    public static Outcome Ask(IAnsiConsole console, PushSettings settings, SyncPlan plan, Action show)
    {
        var env = plan.Environment;
        var existing = ApplyGuard.Check(plan, new ApplyOptions(env.Name, true)).Contains(ApplyBlocker.ExistingSecretNotConfirmed);
        if (existing && !settings.OverwriteSecrets && (settings.Json || settings.Yes))
        {
            return new Outcome(null, $"[red]Push refused: Key Vault secret(s) of {Markup.Escape(string.Join(", ", ApplyGuard.ExistingSecretKeys(plan).Order(StringComparer.Ordinal)))} already exist or could not be checked; pass --overwrite-secrets to write a new version of them.[/]");
        }

        show();

        var overwrite = settings.OverwriteSecrets;
        if (existing && !overwrite)
        {
            overwrite = console.Confirm("[yellow]Existing Key Vault secrets (or secrets that could not be checked) will get a new version.[/] Overwrite them?", false);
            if (!overwrite)
            {
                return Cancelled(console);
            }
        }

        var confirmed = settings.Confirm;
        if (env.IsProtected)
        {
            confirmed ??= settings.Json
                ? throw new InvalidOperationException($"'{env.Name}' is protected; pass --confirm {env.Name}.")
                : console.Prompt(new TextPrompt<string>($"Type [bold]{Markup.Escape(env.Name)}[/] to apply:"));
        }
        else if (!Confirm(console, settings, "Apply these changes?"))
        {
            return Cancelled(console);
        }

        var global = plan.TouchesGlobal && Confirm(console, settings, "[yellow]Global keys are shared by every service.[/] Apply them?");
        if (plan.TouchesGlobal && !global)
        {
            return Cancelled(console);
        }

        return new Outcome(new ApplyOptions(confirmed, global, overwrite));
    }

    private static Outcome Cancelled(IAnsiConsole console)
    {
        console.MarkupLine("Cancelled.");
        return new Outcome(null);
    }

    private static bool Confirm(IAnsiConsole console, PushSettings settings, string question) =>
        settings.Yes || (settings.Json ? throw new InvalidOperationException("--json requires --yes to confirm.") : console.Confirm(question, false));
}
