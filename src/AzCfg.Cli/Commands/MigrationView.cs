using AzCfg.Core.Migration;
using AzCfg.Core.Model;
using Spectre.Console;

namespace AzCfg.Cli.Commands;

/// <summary>
/// Renders a <see cref="MigrationProposal"/> (ADR 0014 amendment 2): one table per classification (Move to service, Global candidates, Keep,
/// Already there, Drift), then the hints. Plain values are shown, Key Vault references only as references — never a resolved secret.
/// </summary>
public static class MigrationView
{
    private static readonly (MigrationClassification Kind, string Title)[] Groups =
    [
        (MigrationClassification.MoveToService, "Move to service"),
        (MigrationClassification.GlobalCandidate, "Global candidates"),
        (MigrationClassification.Keep, "Keep"),
        (MigrationClassification.AlreadyThere, "Already there"),
        (MigrationClassification.Drift, "Drift"),
    ];

    public static void Render(IAnsiConsole console, string title, MigrationProposal proposal)
    {
        console.MarkupLine($"Migration of {Markup.Escape(title)}");
        if (proposal.Items.Count == 0)
        {
            console.MarkupLine("No app settings found.");
        }

        foreach (var (kind, name) in Groups)
        {
            var items = proposal.Items.Where(i => i.Classification == kind).ToList();
            if (items.Count == 0)
            {
                continue;
            }

            console.MarkupLine($"[bold]{name}[/] ({items.Count})");
            var table = new Table().AddColumn("App").AddColumn("Key").AddColumn("Value");
            if (kind == MigrationClassification.Drift)
            {
                table.AddColumn("App Configuration");
            }

            table.AddColumn("Note");
            foreach (var item in items)
            {
                var row = new List<string> { Markup.Escape(item.Remote), Markup.Escape(item.Key), Markup.Escape(Show(item.Key, item.Value)) };
                if (kind == MigrationClassification.Drift)
                {
                    row.Add(Markup.Escape(item.AppConfigurationValue is null ? "-" : Show(item.Key, item.AppConfigurationValue)));
                }

                row.Add(Markup.Escape(item.Reason ?? ""));
                table.AddRow(row.ToArray());
            }

            console.Write(table);
        }

        proposal.Hints.ToList().ForEach(h => console.MarkupLine($"[blue]Hint:[/] {Markup.Escape(h)}"));
        if (proposal.Items.Any(i => i.Classification is MigrationClassification.MoveToService or MigrationClassification.GlobalCandidate))
        {
            console.MarkupLine(Markup.Escape("Next: azcfg promote <ENV>@<REMOTE> <ENV> [--key <PATTERN>] [--global], then add --delete to remove what is already there."));
        }
    }

    private static string Show(string key, ConfigValue value) => value switch
    {
        ConfigValue.Plain p => SecretLikeMasking.Show(key, p.Value)!,
        ConfigValue.KeyVaultRef r => $"kv-ref {r.SecretUri}",
        _ => "(secret)",
    };
}
