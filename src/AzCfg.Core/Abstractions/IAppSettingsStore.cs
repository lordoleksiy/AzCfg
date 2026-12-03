using AzCfg.Core.Sync;

namespace AzCfg.Core.Abstractions;

/// <summary>
/// Port over the App Settings of an App Service / Function App (ADR 0014, RP2). <paramref name="slot"/> <c>null</c> = production.
/// <see cref="ReplaceAsync"/> replaces the whole dictionary; an ETag mismatch (412) is reported in <see cref="ApplyResult.Failed"/>,
/// never thrown. Access errors surface as the Azure exceptions classified by <see cref="IAccessErrorClassifier"/>.
/// </summary>
public interface IAppSettingsStore
{
    Task<AppSettingsSnapshot> ReadAsync(string resourceId, string? slot, CancellationToken ct);

    Task<ApplyResult> ReplaceAsync(string resourceId, string? slot, IReadOnlyDictionary<string, string> settings, string? expectedETag, CancellationToken ct);
}
