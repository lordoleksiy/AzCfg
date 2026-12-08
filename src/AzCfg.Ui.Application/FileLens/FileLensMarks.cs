using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;

namespace AzCfg.Ui.Application.FileLens;

/// <summary>
/// Joins a file's value spans to the key model (ADR 0021 D1, ADR 0020 D1): rows by key, ordinal first, then ignoring case. Sync badges
/// (added, modified, pull, conflict) only for a bound target, whose values are what sync compares; the other badges for any file.
/// </summary>
public static class FileLensMarks
{
    public static IReadOnlyList<FileLensMark> From(
        LocalFileText text, LocalTargetBinding file, ProjectBinding binding, IEnumerable<ConfigRow> rows, IReadOnlySet<string> draftKeys)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(binding);

        var list = rows.ToList();
        var ordinal = list.GroupBy(r => r.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var ignoreCase = list.GroupBy(r => r.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var bound = file == binding.ValuesTarget || file == binding.SecretsTarget;

        return [.. text.Spans.Select(span =>
        {
            var row = ordinal.GetValueOrDefault(span.Key) ?? ignoreCase.GetValueOrDefault(span.Key);
            return new FileLensMark(span.Key, row?.Key, span.Line, span.Start, span.Length, span.IsMasked,
                row is null ? [] : Badges(row, bound, draftKeys));
        })];
    }

    private static List<FileLensBadge> Badges(ConfigRow row, bool bound, IReadOnlySet<string> draftKeys)
    {
        var badges = new List<FileLensBadge>();
        if (bound && !row.IsIgnored && SyncBadge(row.Status) is { } sync)
        {
            badges.Add(sync);
        }

        if (row.Copies is not null)
        {
            badges.Add(FileLensBadge.Duplicate);
        }

        if (row.IsUnmanaged)
        {
            badges.Add(FileLensBadge.Unmanaged);
        }

        if (row.OverriddenBy is not null)
        {
            badges.Add(FileLensBadge.Overridden);
        }

        if (row.Local?.Scope == ConfigScope.Global || row.Remote?.Scope == ConfigScope.Global)
        {
            badges.Add(FileLensBadge.Global);
        }

        if (row.HasProblem)
        {
            badges.Add(FileLensBadge.Problem);
        }

        if (draftKeys.Contains(row.Key))
        {
            badges.Add(FileLensBadge.Draft);
        }

        return badges;
    }

    private static FileLensBadge? SyncBadge(DiffKind? status) => status switch
    {
        DiffKind.LocalAdded => FileLensBadge.Added,
        DiffKind.LocalModified => FileLensBadge.Modified,
        DiffKind.RemoteModified or DiffKind.RemoteDeleted => FileLensBadge.Pull,
        DiffKind.Conflict => FileLensBadge.Conflict,
        _ => null,
    };
}
