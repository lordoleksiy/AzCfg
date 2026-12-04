using System.Collections.Concurrent;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>
/// The <see cref="LocalFileStamp"/> each patchable local file had when azcfg last read or wrote it (ADR 0019 D3). A local edit
/// passes it as <see cref="LocalPatch.ExpectedStamp"/>, so a file changed in between (an editor, <c>dotnet user-secrets</c>) is
/// refused instead of overwritten; reading the files again (Reload) records the new stamps.
/// </summary>
internal sealed class LocalStampStore
{
    private readonly ConcurrentDictionary<LocalTargetBinding, LocalFileStamp> _stamps = new();

    public LocalFileStamp? Get(LocalTargetBinding target) => _stamps.GetValueOrDefault(target);

    public void Set(LocalTargetBinding target, LocalFileStamp stamp) => _stamps[target] = stamp;
}
