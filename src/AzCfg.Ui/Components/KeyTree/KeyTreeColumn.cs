using Microsoft.AspNetCore.Components;

namespace AzCfg.Ui.Components.KeyTree;

/// <summary>
/// A column of <c>KeyTreeGrid</c> after the key column. <see cref="Width"/> is the default CSS grid track size ("1fr", "160px");
/// a resized column uses its saved px width instead. <see cref="DefaultVisible"/> = false makes an optional column the user turns
/// on in the column chooser. <see cref="Key"/> names the column in the saved layout (defaults to <see cref="Title"/>; set it when
/// the title changes with context, e.g. carries an environment name). A column with an empty title (actions) is neither
/// resizable nor offered in the chooser.
/// </summary>
public sealed record KeyTreeColumn<TRow>(string Title, string Width, RenderFragment<KeyTreeRow<TRow>> Cell, bool DefaultVisible = true, string? Key = null)
    where TRow : class
{
    /// <summary>The column's name in the saved layout.</summary>
    public string LayoutKey => Key ?? Title;

    /// <summary>Whether the column has a resize handle and a chooser entry.</summary>
    public bool IsConfigurable => Title.Length > 0;
}
