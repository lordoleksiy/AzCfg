using AzCfg.Core.Model;
using AzCfg.Core.Security;

namespace AzCfg.Core.Duplicates;

/// <summary>
/// Finds keys present in two or more files of one runtime layer group (ADR 0020 D3). The runtime group is the bound values and
/// secrets targets, <c>appsettings.json</c> and <c>appsettings.local.json</c> (or a custom local file), user-secrets and
/// <c>local.settings.json</c>; every other <c>appsettings.{Env}.json</c> is a group of its own and never compared (an override is normal).
/// Keys compare ordinal: keys that differ only in case are not duplicates.
/// </summary>
public static class DuplicateDetector
{
    private const string Runtime = "runtime";

    /// <summary>Duplicates of <paramref name="files"/> (the existing files of the file set), ordered by key (ordinal); copies keep the order of <paramref name="files"/>.</summary>
    public static IReadOnlyList<LocalCopies> Find(ProjectBinding binding, IReadOnlyList<DuplicateFile> files)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(files);

        Dictionary<(string Group, string Key), List<LocalCopy>> copies = [];
        foreach (var file in files)
        {
            var group = GroupOf(binding, file.Target);
            foreach (var value in file.Values)
            {
                var key = (group, value.Key);
                if (!copies.TryGetValue(key, out var list))
                {
                    copies[key] = list = [];
                }

                if (!list.Exists(c => c.Target == file.Target))
                {
                    list.Add(new(file.Target, value, IsSecret(binding, file.Target, value.Key)));
                }
            }
        }

        return [.. copies
            .Where(c => c.Value.Count > 1)
            .OrderBy(c => c.Key.Key, StringComparer.Ordinal)
            .ThenBy(c => c.Key.Group, StringComparer.Ordinal)
            .Select(c => new LocalCopies(c.Key.Key, c.Value))];
    }

    /// <summary>The runtime layer group of <paramref name="target"/>: the same string = values are compared (ADR 0020 D3).</summary>
    public static string GroupOf(ProjectBinding binding, LocalTargetBinding target)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(target);

        if (target == binding.ValuesTarget || target == binding.SecretsTarget || target.Kind != LocalTargetKind.AppSettings)
        {
            return Runtime;
        }

        var name = target.ResolvedFileName;
        return name.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase) ? Runtime : "env:" + name.ToLowerInvariant();
    }

    private static bool IsSecret(ProjectBinding binding, LocalTargetBinding target, string key) =>
        target.Kind == LocalTargetKind.UserSecrets || LocalSecrecy.IsMasked(key, target, binding);
}
