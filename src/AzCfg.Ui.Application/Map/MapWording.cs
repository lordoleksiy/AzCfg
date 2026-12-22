using AzCfg.Core.Map;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Application.Map;

/// <summary>Words of the map. Secrets are compared by reference, so they are never "the same value".</summary>
public static class MapWording
{
    public const string Unreferenced = "Not referenced by App Configuration or bound apps";

    public static string Relation(MapCell? cell) => cell switch
    {
        null => "no local project",
        { Relation: MapRelation.Same, IsSecret: true } => "same reference",
        { Relation: MapRelation.Same } => "same value",
        { Relation: MapRelation.Different, IsSecret: true } => "different reference",
        { Relation: MapRelation.Different } => "different value",
        { Relation: MapRelation.Missing } => "missing",
        { Relation: MapRelation.Unavailable } => "could not be read",
        _ => "not compared (local secret)",
    };

    public static string Scope(MapCell cell) => cell.Scope switch
    {
        ConfigScope.Global => "global",
        ConfigScope.Service => "service",
        _ => "none",
    };
}
