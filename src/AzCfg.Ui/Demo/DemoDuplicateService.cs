using AzCfg.Core.Abstractions;
using AzCfg.Core.Duplicates;
using AzCfg.Core.Model;
using AzCfg.Ui.Application.Configuration;

namespace AzCfg.Ui.Demo;

/// <summary>
/// The demo's <see cref="IDuplicateService"/> (ADR 0020 D3): compares the bound values and secrets targets read through the registered
/// <see cref="ILocalTarget"/>s, so the sample project's duplicate can be shown and resolved without the real file set.
/// Keep this copy / Move to patch the in-memory targets; a secret never goes into a tracked <c>appsettings.json</c>.
/// </summary>
public sealed class DemoDuplicateService(IEnumerable<ILocalTarget> targets) : IDuplicateService
{
    public async Task<IReadOnlyList<LocalCopies>> FindAsync(ProjectBinding binding, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        var byKey = new SortedDictionary<string, List<LocalCopy>>(StringComparer.Ordinal);
        foreach (var target in Files(binding))
        {
            foreach (var value in await Reader(target).ReadAsync(target, ct))
            {
                (byKey.TryGetValue(value.Key, out var list) ? list : byKey[value.Key] = []).Add(new LocalCopy(target, value, IsSecret(target)));
            }
        }

        return [.. byKey.Where(p => p.Value.Count > 1).Select(p => new LocalCopies(p.Key, p.Value))];
    }

    public async Task ResolveAsync(ProjectBinding binding, DuplicateResolution resolution, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(resolution);
        var copies = (await FindAsync(binding, ct)).FirstOrDefault(c => c.Key == resolution.Key)
            ?? throw new InvalidOperationException($"{resolution.Key} is no longer a duplicate.");
        var source = copies.Copies.FirstOrDefault(c => c.Target == resolution.Source)
            ?? throw new InvalidOperationException("The source file no longer has the key.");
        if (!Files(binding).Contains(resolution.Destination))
        {
            throw new InvalidOperationException("The destination is not a file of the project.");
        }

        if (source.IsSecret && resolution.Destination.Kind == LocalTargetKind.AppSettings)
        {
            throw new InvalidOperationException($"{resolution.Key} is a secret and cannot be written to a tracked file.");
        }

        if (resolution.Destination != resolution.Source)
        {
            await Patch(resolution.Destination, new LocalPatch([source.Value], []), ct);
        }

        foreach (var copy in copies.Copies.Where(c => c.Target != resolution.Destination))
        {
            await Patch(copy.Target, new LocalPatch([], [resolution.Key]), ct);
        }
    }

    private static IReadOnlyList<LocalTargetBinding> Files(ProjectBinding binding) =>
        binding.ValuesTarget == binding.SecretsTarget ? [binding.ValuesTarget] : [binding.ValuesTarget, binding.SecretsTarget];

    private static bool IsSecret(LocalTargetBinding target) => target.Kind is LocalTargetKind.UserSecrets;

    private ILocalTarget Reader(LocalTargetBinding target) => targets.First(t => t.Kind == target.Kind);

    private Task Patch(LocalTargetBinding target, LocalPatch patch, CancellationToken ct) => DemoLocalPatch.ApplyAsync(Reader(target), target, patch, ct);
}
