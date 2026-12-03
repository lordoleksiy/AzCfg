using System.Globalization;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Sync;

namespace AzCfg.Infrastructure.InMemory;

/// <summary>
/// In-memory <see cref="IAppSettingsStore"/>: one dictionary per (app, slot). The ETag is a counter that changes on every
/// replace; a stale or unknown <c>expectedETag</c> returns <c>ApplyResult(0, keys)</c>; <c>null</c> writes unconditionally.
/// Apps and slots are created on first use; <see cref="Seed"/> sets initial settings.
/// </summary>
public sealed class InMemoryAppSettingsStore : IAppSettingsStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(string Id, string Slot), (Dictionary<string, string> Settings, int Version)> _apps = [];

    public void Seed(string resourceId, IReadOnlyDictionary<string, string> settings, string? slot = null)
    {
        lock (_gate)
        {
            var key = Key(resourceId, slot);
            var version = _apps.TryGetValue(key, out var existing) ? existing.Version + 1 : 1;
            _apps[key] = (new Dictionary<string, string>(settings, StringComparer.Ordinal), version);
        }
    }

    public Task<AppSettingsSnapshot> ReadAsync(string resourceId, string? slot, CancellationToken ct)
    {
        lock (_gate)
        {
            var (settings, version) = Get(resourceId, slot);
            return Task.FromResult(new AppSettingsSnapshot(new Dictionary<string, string>(settings, StringComparer.Ordinal), ETag(version)));
        }
    }

    public Task<ApplyResult> ReplaceAsync(string resourceId, string? slot, IReadOnlyDictionary<string, string> settings, string? expectedETag, CancellationToken ct)
    {
        lock (_gate)
        {
            var (_, version) = Get(resourceId, slot);
            if (expectedETag is not null && expectedETag != ETag(version))
            {
                return Task.FromResult(new ApplyResult(0, [.. settings.Keys]));
            }

            _apps[Key(resourceId, slot)] = (new Dictionary<string, string>(settings, StringComparer.Ordinal), version + 1);
            return Task.FromResult(new ApplyResult(settings.Count, []));
        }
    }

    private static (string, string) Key(string resourceId, string? slot) => (resourceId.ToUpperInvariant(), slot?.ToUpperInvariant() ?? "");

    private static string ETag(int version) => version.ToString(CultureInfo.InvariantCulture);

    private (Dictionary<string, string> Settings, int Version) Get(string resourceId, string? slot) =>
        _apps.TryGetValue(Key(resourceId, slot), out var app) ? app : ([], 0);
}
