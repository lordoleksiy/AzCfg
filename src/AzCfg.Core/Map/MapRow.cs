namespace AzCfg.Core.Map;

/// <summary>
/// One key of a service; <c>Cells[i]</c> belongs to <c>EnvironmentMap.Columns[i]</c> and is <c>null</c> only in the local column when
/// there is no local project. The flags count environments only and are <c>false</c> for a row the bound project ignores (ADR 0023 D2, D3).
/// </summary>
public sealed record MapRow(string Key, IReadOnlyList<MapCell?> Cells, bool HasMissing, bool HasDifference, bool Ignored);
