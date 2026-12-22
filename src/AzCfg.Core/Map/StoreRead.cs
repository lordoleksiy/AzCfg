using AzCfg.Core.Health;
using AzCfg.Core.Model;

namespace AzCfg.Core.Map;

/// <summary>One environment as read for the map: raw entries of all services, or the failure.</summary>
public sealed record StoreRead(ConfigEnvironment Environment, IReadOnlyList<StoreEntry> Entries, AccessFailure? Failure = null);
