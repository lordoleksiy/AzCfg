namespace AzCfg.Infrastructure.Azure;

/// <summary>Seam over the ARM application-settings calls of a Web App / Function App (or one of its slots); faked in tests.</summary>
internal interface IArmAppSettingsClient
{
    Task<IReadOnlyDictionary<string, string>> ListAsync(string resourceId, string? slot, CancellationToken ct);

    Task UpdateAsync(string resourceId, string? slot, IReadOnlyDictionary<string, string> settings, CancellationToken ct);
}
