namespace AzCfg.Ui.Application.Map;

/// <summary>
/// What one map cell shows. <see cref="Text"/> is the plain value, the secret name or the mask, never a secret value.
/// </summary>
public sealed record MapCellView(MapCellKind Kind, string Text, string Title, bool Different, bool Inherited)
{
    /// <summary>Another environment of the row references the same secret in the same vault (ADR 0024 D8): a hint, not a problem.</summary>
    public bool SameSecret { get; init; }

    public static MapCellView Empty { get; } = new(MapCellKind.Empty, "–", "No local project", false, false);
}
