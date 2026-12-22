namespace AzCfg.Core.Map;

/// <summary>A service (key prefix) or the <c>global</c> scope with its keys, ordered by key (ordinal). Needs no local project (ADR 0023 D1).</summary>
public sealed record MapService(string Name, bool IsGlobal, MapProject? Project, IReadOnlyList<MapRow> Rows);
