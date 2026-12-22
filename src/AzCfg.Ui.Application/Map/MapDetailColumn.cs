using AzCfg.Core.Map;

namespace AzCfg.Ui.Application.Map;

/// <summary>One column of the inspector: what the key is in that environment (or local) and where it comes from.</summary>
public sealed record MapDetailColumn(
    string Column,
    MapCellView View,
    string Relation,
    string? Vault,
    string? Scope,
    string? Label,
    string? LocalFile);
