using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using Spectre.Console;

namespace AzCfg.Cli.Commands;

/// <summary>
/// Renders a plan as tables of changes (with each key's label, <c>(none)</c> when unlabeled) and conflicts, followed by its
/// warnings; empty tables are omitted. Secrets appear by key and secret name only.
/// </summary>
public static class PlanView
{
    public static void Render(IAnsiConsole console, SyncPlan plan)
    {
        if (plan.Changes.Count > 0)
        {
            var changes = new Table().AddColumns("Change", "Scope", "Key", "Label", "Secret");
            foreach (var c in plan.Changes)
            {
                var entry = (c.After ?? c.Before)!;
                changes.AddRow(
                    KindText(c),
                    entry.Scope.ToString(),
                    Markup.Escape(entry.Key),
                    Markup.Escape(entry.Label ?? "(none)"),
                    Markup.Escape(c.SecretName ?? string.Empty));
            }

            console.Write(changes);
        }

        if (plan.Conflicts.Count > 0)
        {
            var conflicts = new Table().Title("[yellow]Conflicts[/]").AddColumns("Scope", "Key");
            plan.Conflicts.ToList().ForEach(c => conflicts.AddRow((c.Local ?? c.Remote ?? c.Base)!.Scope.ToString(), Markup.Escape(c.Key)));
            console.Write(conflicts);
        }

        WarningsView.Render(console, plan.Warnings);
        RenderLocalOnly(console, plan);
    }

    /// <summary>Human text of a change: new secrets and Key Vault references are named as such (ADR 0018).</summary>
    private static string KindText(Change c) => c switch
    {
        { Kind: ChangeKind.CreateSecret } => "Add secret",
        { Kind: ChangeKind.Add, After.Value: ConfigValue.KeyVaultRef } => "Add reference",
        { Kind: ChangeKind.Update, After.Value: ConfigValue.KeyVaultRef } => "Update reference",
        _ => c.Kind.ToString(),
    };

    /// <summary>Unmanaged keys of a tracked <c>appsettings*.json</c> (ADR 0017 D3): listed, not pushed unless selected with <c>--key</c>.</summary>
    public static void RenderLocalOnly(IAnsiConsole console, SyncPlan plan)
    {
        if (plan.LocalOnly.Count > 0)
        {
            console.MarkupLineInterpolated($"{plan.LocalOnly.Count} key(s) local only, not pushed (select with --key): {string.Join(", ", plan.LocalOnly)}");
        }
    }
}
