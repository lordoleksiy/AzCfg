using AzCfg.Core.Abstractions;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Tests.Fakes;

/// <summary>In-memory App Settings per <c>resourceId[@slot]</c>; the ETag changes on every replace, a stale ETag fails every key.</summary>
internal sealed class FakeAppSettingsStore : IAppSettingsStore
{
    private readonly Dictionary<string, (Dictionary<string, string> Settings, int Version)> _apps = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Calls { get; } = [];

    public void Set(string resourceId, string? slot, IReadOnlyDictionary<string, string> settings)
    {
        var key = Key(resourceId, slot);
        var version = _apps.TryGetValue(key, out var app) ? app.Version + 1 : 1;
        _apps[key] = (new Dictionary<string, string>(settings, StringComparer.OrdinalIgnoreCase), version);
    }

    public IReadOnlyDictionary<string, string> Get(string resourceId, string? slot = null) =>
        _apps.TryGetValue(Key(resourceId, slot), out var app) ? app.Settings : new Dictionary<string, string>();

    public Task<AppSettingsSnapshot> ReadAsync(string resourceId, string? slot, CancellationToken ct)
    {
        Calls.Add($"read {Key(resourceId, slot)}");
        var snapshot = _apps.TryGetValue(Key(resourceId, slot), out var app)
            ? new AppSettingsSnapshot(new Dictionary<string, string>(app.Settings, StringComparer.OrdinalIgnoreCase), $"v{app.Version}")
            : new AppSettingsSnapshot(new Dictionary<string, string>(), null);
        return Task.FromResult(snapshot);
    }

    public Task<ApplyResult> ReplaceAsync(string resourceId, string? slot, IReadOnlyDictionary<string, string> settings, string? expectedETag, CancellationToken ct)
    {
        var key = Key(resourceId, slot);
        Calls.Add($"replace {key}");
        var current = _apps.TryGetValue(key, out var app) ? $"v{app.Version}" : null;
        if (current != expectedETag)
        {
            return Task.FromResult(new ApplyResult(0, settings.Keys.ToList()));
        }

        Set(resourceId, slot, settings);
        return Task.FromResult(new ApplyResult(settings.Count, []));
    }

    private static string Key(string resourceId, string? slot) => slot is null ? resourceId : $"{resourceId}@{slot}";
}
