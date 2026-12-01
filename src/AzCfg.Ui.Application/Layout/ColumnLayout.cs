namespace AzCfg.Ui.Application.Layout;

/// <summary>Saved state of one grid column: <see cref="Width"/> in px (<c>null</c> = the column's default), visibility.</summary>
public sealed record ColumnLayout(int? Width, bool Visible = true);
