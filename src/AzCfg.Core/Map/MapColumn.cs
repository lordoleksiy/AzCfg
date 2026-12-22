using AzCfg.Core.Health;

namespace AzCfg.Core.Map;

/// <summary>A column of the map: <c>local</c> or an environment. <see cref="Reason"/> says, without values, why a store could not be read.</summary>
public sealed record MapColumn(string Name, bool IsLocal, bool IsProtected, EnvironmentAccess Access, string? Reason = null);
