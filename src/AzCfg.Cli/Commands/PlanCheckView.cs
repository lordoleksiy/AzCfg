using AzCfg.Core.Mapping;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using Spectre.Console;

namespace AzCfg.Cli.Commands;

/// <summary>
/// Renders a <see cref="PlanCheck"/> (ADR 0024 D3) grouped by status: rows that need a value, blocked rows with the reason sentence,
/// ready rows and rows that need no change. Never prints a secret value: a sensitive row shows the secret action, vault and name.
/// </summary>
public static class PlanCheckView
{
    private static readonly PlanStatus[] Order = [PlanStatus.RequiresInput, PlanStatus.Blocked, PlanStatus.Ready, PlanStatus.NoChange];

    /// <summary>Whether every row in <paramref name="selected"/> (<c>null</c> = all) is ready or needs no change.</summary>
    public static bool CanApply(PlanCheck check, IReadOnlySet<ScopedKey>? selected) =>
        Selected(check, selected).All(r => r.Status is PlanStatus.Ready or PlanStatus.NoChange);

    public static IReadOnlyList<PlanCheckRow> Selected(PlanCheck check, IReadOnlySet<ScopedKey>? selected) =>
        selected is null ? check.Rows : [.. check.Rows.Where(r => selected.Contains(r.Id))];

    public static void Render(IAnsiConsole console, PlanCheck check, IReadOnlySet<ScopedKey>? selected = null)
    {
        var rows = Selected(check, selected);
        console.MarkupLineInterpolated($"Plan for service {check.Service}: {check.Source ?? "(edit)"} -> {check.Target}");
        foreach (var status in Order)
        {
            var group = rows.Where(r => r.Status == status).ToList();
            if (group.Count == 0)
            {
                continue;
            }

            var table = new Table().Title($"{PlanFiles.StatusWord(status)} ({group.Count})").AddColumns("Key", "Scope", "Change", "Details");
            foreach (var row in group)
            {
                table.AddRow(Markup.Escape(row.Key), row.Scope.ToString(), Markup.Escape(Operation(row)), Markup.Escape(Details(row)));
            }

            console.Write(table);
        }

        WarningsView.Render(console, check.Warnings);
        console.MarkupLineInterpolated($"{rows.Count} row(s): {string.Join(", ", Order.Select(s => (s, n: rows.Count(r => r.Status == s))).Where(t => t.n > 0).Select(t => $"{t.n} {PlanFiles.StatusWord(t.s)}"))}.");
    }

    /// <summary>What to do about a row that cannot be applied; one sentence, never a value.</summary>
    public static string Advice(PlanCheckRow row) => row.Status switch
    {
        PlanStatus.RequiresInput => "give its value (run 'azcfg push --in FILE' in a terminal) or turn it into a reference to an existing secret",
        PlanStatus.Blocked => row.Reason switch
        {
            PlanReason.Stale => "it changed in Azure since the plan was made: look at the current value, then make the plan again or use Plan again in 'azcfg ui --review FILE'",
            PlanReason.SecretUpdated => "the secret changed since the plan: applied already, or written by someone else; ask the person, then plan again",
            PlanReason.VaultUnknown => "no Key Vault is known for this environment: run 'azcfg push --in FILE' in a terminal to choose one",
            PlanReason.SecretValueInFile => "remove the value from the file; secret values are only typed at apply",
            PlanReason.DuplicateSecret => "another row writes the same secret; link one of them to the secret with a reference",
            _ => "fix it in the file, or leave it out with --key",
        },
        _ => string.Empty,
    };

    private static string Operation(PlanCheckRow row) => row.Operation switch
    {
        PlanOperation.Delete => "delete",
        PlanOperation.Reference => "reference",
        _ => row.Sensitive ? "set secret" : "set",
    };

    private static string Details(PlanCheckRow row)
    {
        if (row.Status is PlanStatus.RequiresInput or PlanStatus.Blocked)
        {
            return (row.Message ?? row.Reason?.ToString() ?? string.Empty) + (row.Status == PlanStatus.RequiresInput ? SecretText(row, " ") : string.Empty);
        }

        if (row.Sensitive || row.SecretName is not null)
        {
            return SecretText(row, string.Empty);
        }

        return row.Operation == PlanOperation.Delete ? string.Empty : SecretLikeMasking.Show(row.Key, row.Value) ?? string.Empty;
    }

    private static string SecretText(PlanCheckRow row, string prefix)
    {
        if (row.SecretName is null)
        {
            return string.Empty;
        }

        var action = row.SecretAction switch
        {
            SecretAction.NewSecret => "new secret",
            SecretAction.NewVersion => "new version",
            SecretAction.LinkExisting => "link to existing secret",
            _ => "secret",
        };
        return $"{prefix}{action} {row.Vault}/{row.SecretName}";
    }
}
