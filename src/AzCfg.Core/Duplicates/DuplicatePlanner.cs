using AzCfg.Core.Model;

namespace AzCfg.Core.Duplicates;

/// <summary>
/// Turns a <see cref="DuplicateResolution"/> into per-file patches (ADR 0020 D3), destination first and removals after, so every
/// intermediate state still has the key at least once. Values stay <see cref="LocalValue"/>s and are never printed.
/// </summary>
public static class DuplicatePlanner
{
    /// <summary>
    /// Plans <paramref name="resolution"/>. "Keep this copy" (source = destination) removes the key from every other copy;
    /// "Move to" sets the source's value in the destination and removes the key from every other copy. When
    /// <paramref name="groupFiles"/> is given the destination may be any of them, else only a file that holds a copy.
    /// Throws <see cref="InvalidOperationException"/> for another key, a source that is not a copy, a destination outside the
    /// group, or a secret copy moved into a tracked <see cref="LocalTargetKind.AppSettings"/> file.
    /// </summary>
    public static IReadOnlyList<DuplicatePatch> Plan(LocalCopies copies, DuplicateResolution resolution, IReadOnlyCollection<LocalTargetBinding>? groupFiles = null)
    {
        ArgumentNullException.ThrowIfNull(copies);
        ArgumentNullException.ThrowIfNull(resolution);

        if (!string.Equals(copies.Key, resolution.Key, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The resolution is for '{resolution.Key}', not '{copies.Key}'.");
        }

        var source = copies.Copies.FirstOrDefault(c => c.Target == resolution.Source)
            ?? throw new InvalidOperationException($"'{copies.Key}' has no copy in {resolution.Source.ResolvedFileName}.");
        var destination = resolution.Destination;
        var holdsCopy = copies.Copies.Any(c => c.Target == destination);
        if (!holdsCopy && groupFiles?.Contains(destination) != true)
        {
            throw new InvalidOperationException($"{destination.ResolvedFileName} is not a file of the layer that holds '{copies.Key}'.");
        }

        List<DuplicatePatch> plan = [];
        if (destination != resolution.Source)
        {
            if (source.IsSecret && destination.Kind == LocalTargetKind.AppSettings)
            {
                throw new InvalidOperationException($"A secret value cannot be moved into the tracked {destination.ResolvedFileName}.");
            }

            plan.Add(new(destination, new([source.Value], [])));
        }

        plan.AddRange(copies.Copies
            .Where(c => c.Target != destination)
            .Select(c => new DuplicatePatch(c.Target, new([], [copies.Key]))));
        return plan;
    }
}
