using AzCfg.Core.Model;

namespace AzCfg.Core.Migration;

/// <summary>One bound app of the workspace for one environment: its remote name, service and App Settings entries (canonical keys, all <see cref="ConfigScope.Service"/>).</summary>
public sealed record MigrationApp(string Remote, string Service, IReadOnlyList<ConfigEntry> Settings, IReadOnlyList<string>? Keep = null);
