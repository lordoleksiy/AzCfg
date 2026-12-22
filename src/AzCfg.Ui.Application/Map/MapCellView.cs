namespace AzCfg.Ui.Application.Map;

/// <summary>
/// What one map cell shows. <see cref="Text"/> is the plain value, the secret name or the mask, never a secret value.
/// </summary>
public sealed record MapCellView(MapCellKind Kind, string Text, string Title, bool Different, bool Inherited)
{
    public static MapCellView Empty { get; } = new(MapCellKind.Empty, "–", "No local project", false, false);
}
