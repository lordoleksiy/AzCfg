using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Ui.Application.Configuration;

public sealed record ConfigurationView(ProjectBinding Binding, ConfigEnvironment Environment, bool IsRemoteOnly,
    IReadOnlyList<ConfigRow> Rows, IReadOnlyList<SyncWarning> Warnings, DateTimeOffset LoadedAt)
{
    /// <summary>The remote read behind the view (ADR 0019): reused by a reload after a local write; its <see cref="RemoteSnapshot.Summary"/> feeds the project header.</summary>
    public RemoteSnapshot? Snapshot { get; init; }
}
