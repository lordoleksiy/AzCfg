using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using Spectre.Console;

namespace AzCfg.Cli.Commands;

/// <summary>
/// Renders a plan as tables of changes (with each key's label, <c>(none)</c> when unlabeled) and conflicts, followed by its
/// warnings; empty tables are omitted. Secrets appear by key and secret name only. A plan with secret changes gets an
/// <c>Action</c> column: what happens to the secret (new secret, new version, link to an existing secret), <c>vault/secret</c>, and the
/// rename pair of a key that was linked to the secret of a locally deleted key (ADR 0018 amendment 2, B1, B3).
/// </summary>
public static class PlanView
{
    public static void Render(IAnsiConsole console, SyncPlan plan)
    {
        if (plan.Changes.Count > 0)
        {
            var withActions = plan.Changes.Any(c => c.SecretAction is not null);
            var changes = new Table().AddColumns("Change", "Scope", "Key", "Label", "Secret");
            if (withActions)
            {
                changes.AddColumn("Action");
            }

            foreach (var c in plan.Changes)
            {
                var entry = (c.After ?? c.Before)!;
                List<string> cells =
                [
                    KindText(c),
                    entry.Scope.ToString(),
                    Markup.Escape(entry.Key),
                    Markup.Escape(entry.Label ?? "(none)"),
                    Markup.Escape(c.SecretName ?? string.Empty),
                ];
                if (withActions)
                {
                    cells.Add(Markup.Escape(ActionText(c)));
                }

                changes.AddRow([.. cells]);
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

    /// <summary>What happens to the secret, <c>vault/secret</c> and the rename pair; empty for a change without a secret action.</summary>
    private static string ActionText(Change c)
    {
        if (c.SecretAction is not { } action)
        {
            return string.Empty;
        }

        var text = action switch
        {
            SecretAction.NewSecret => "New secret",
            SecretAction.NewVersion => "New version",
            _ => "Link to existing secret",
        };
        return $"{text} {c.Vault}/{c.SecretName}" + (c.RenamedFrom is { } renamed ? $", renamed from {renamed}" : string.Empty);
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
