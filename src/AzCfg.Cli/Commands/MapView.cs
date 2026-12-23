using AzCfg.Core.Health;
using AzCfg.Core.Map;
using Spectre.Console;

namespace AzCfg.Cli.Commands;

/// <summary>Output of <c>diff --services</c> (ADR 0023 D8): one table per service, then the unreferenced secrets. Never prints a secret value.</summary>
public static class MapView
{
    /// <summary>Rows with a missing key or a difference (all with <paramref name="same"/>), services without such rows left out; secret-like plain values masked.</summary>
    public static EnvironmentMap Shown(EnvironmentMap map, bool same) => map with
    {
        Services = [.. map.Services
            .Select(s => s with { Rows = [.. s.Rows.Where(r => same || r.HasMissing || r.HasDifference).Select(Mask)] })
            .Where(s => s.Rows.Count > 0)],
    };

    public static void Render(IAnsiConsole console, EnvironmentMap shown, int totalRows)
    {
        foreach (var column in shown.Columns.Where(c => c.Access != EnvironmentAccess.Ok))
        {
            console.MarkupLine($"[yellow]{Markup.Escape(column.Name)} could not be read: {Markup.Escape(column.Reason ?? column.Access.ToString())}[/]");
        }

        foreach (var service in shown.Services)
        {
            var table = new Table().Title(Markup.Escape(service.Name)).AddColumn("Key");
            foreach (var column in shown.Columns)
            {
                table.AddColumn(Markup.Escape(column.Name));
            }

            foreach (var row in service.Rows)
            {
                table.AddRow([Markup.Escape(row.Ignored ? $"{row.Key} (ignored)" : row.Key), .. row.Cells.Select(c => Markup.Escape(Text(c)))]);
            }

            console.Write(table);
        }

        if (shown.Services.Count == 0)
        {
            console.MarkupLine("No differences between environments.");
        }

        if (shown.Services.Any(s => s.Rows.Any(r => r.Cells.Any(c => c is { SameSecret: true }))))
        {
            console.MarkupLine("≡ = the same secret (same vault and name) is referenced in another environment too.");
        }

        var hidden = totalRows - shown.Services.Sum(s => s.Rows.Count);
        if (hidden > 0)
        {
            console.MarkupLine($"{hidden} keys without differences hidden (use --same).");
        }

        if (shown.Secrets is { } secrets)
        {
            RenderSecrets(console, secrets);
        }
    }

    private static void RenderSecrets(IAnsiConsole console, MapSecrets secrets)
    {
        if (secrets.Unread.Count > 0 && secrets.Vaults.Any(v => v.Unreferenced.Count > 0))
        {
            console.MarkupLine($"[yellow]Not read: {Markup.Escape(string.Join(", ", secrets.Unread))}. Secrets listed below may be referenced there.[/]");
        }

        foreach (var vault in secrets.Vaults)
        {
            var host = Markup.Escape(vault.Vault.Host);
            if (vault.Access != EnvironmentAccess.Ok)
            {
                console.MarkupLine($"[yellow]{host} could not be read: {Markup.Escape(vault.Reason ?? vault.Access.ToString())}[/]");
            }
            else if (vault.Unreferenced.Count > 0)
            {
                console.MarkupLine($"{host}: {vault.Unreferenced.Count} of {vault.SecretCount} secrets not referenced by App Configuration or bound apps:");
                foreach (var secret in vault.Unreferenced)
                {
                    console.MarkupLine($"  {Markup.Escape(secret.Name)}{(secret.Enabled ? "" : " (disabled)")}");
                }
            }
        }
    }

    private static MapRow Mask(MapRow row) =>
        row with { Cells = [.. row.Cells.Select(c => c is null ? null : c with { Plain = SecretLikeMasking.Show(row.Key, c.Plain) })] };

    private static string Text(MapCell? cell)
    {
        var value = cell switch
        {
            null => "-",
            { Relation: MapRelation.Missing } => "missing",
            { Relation: MapRelation.Unavailable } => "?",
            { IsSecret: true } => cell.SecretName is null ? "(secret)" : $"(secret {cell.SecretName})",
            _ => cell.Plain ?? "",
        };
        return cell?.Relation == MapRelation.Different ? $"≠ {value}" : cell is { SameSecret: true } ? $"≡ {value}" : value;
    }
}
