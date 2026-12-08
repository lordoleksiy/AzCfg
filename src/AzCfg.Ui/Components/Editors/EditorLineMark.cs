namespace AzCfg.Ui.Components.Editors;

/// <summary>A glyph-margin decoration of a <see cref="CodeEditor"/> line (File lens, ADR 0021 D1): a global CSS class and a hover text.</summary>
public sealed record EditorLineMark(int Line, string CssClass, string Hover);
