using AzCfg.Core.Map;
using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Ui.Application.Security;

namespace AzCfg.Ui.Application.Map;

/// <summary>Maps a <see cref="MapCell"/> to what is shown and said about it (ADR 0023 D3, D4, D5).</summary>
public static class MapCellPresenter
{
    public static MapCellView Present(string key, MapCell? cell, MapColumn column, MapService service)
    {
        if (cell is null)
        {
            return MapCellView.Empty;
        }

        var inherited = cell.Scope == ConfigScope.Global && !service.IsGlobal;
        var different = cell.Relation == MapRelation.Different && !column.IsLocal;
        switch (cell.Relation)
        {
            case MapRelation.Unavailable:
                return new MapCellView(MapCellKind.Unavailable, "unavailable", column.Reason ?? "Could not be read", false, false);
            case MapRelation.Missing:
                return new MapCellView(MapCellKind.Missing, "missing", $"No such key in {column.Name}", false, false);
        }

        if (cell.IsSecret)
        {
            var name = cell.SecretName;
            var text = name ?? SecretPolicy.Mask;
            var title = name is null
                ? "Local secret: never shown"
                : cell.Relation == MapRelation.Same ? $"Key Vault secret {name}: same reference" : $"Key Vault secret {name}";
            return new MapCellView(MapCellKind.Secret, text, title, different, inherited) { SameSecret = cell.SameSecret };
        }

        // the same display rule as `azcfg diff --services` (ADR 0018 amendment 1): a password stored as a plain value is not shown on a home screen
        if (cell.Plain is not null && SecretLikeKey.IsSecretLike(key))
        {
            return new MapCellView(MapCellKind.Value, SecretPolicy.Mask, "Plain value of a secret-like key: hidden here", different, inherited);
        }

        var value = cell.Plain ?? string.Empty;
        return new MapCellView(MapCellKind.Value, value, value, different, inherited);
    }
}
