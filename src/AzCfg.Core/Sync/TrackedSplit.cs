using AzCfg.Core.Model;

namespace AzCfg.Core.Sync;

/// <summary>The values of a tracked <c>appsettings*.json</c> split by <see cref="TrackedFile.Split"/>.</summary>
internal sealed record TrackedSplit(IReadOnlyList<LocalValue> Managed, IReadOnlyList<string> LocalOnly, IReadOnlyList<SyncWarning> Warnings);
