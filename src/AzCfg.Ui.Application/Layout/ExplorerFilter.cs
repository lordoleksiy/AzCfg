namespace AzCfg.Ui.Application.Layout;

/// <summary>
/// The WORKSPACE explorer filter of one workspace root: substring <see cref="Text"/> on project/solution names and the
/// chips Apps (hide libraries/tests), Bound and Shared.
/// </summary>
public sealed record ExplorerFilter(string? Text = null, bool AppsOnly = false, bool BoundOnly = false, bool SharedOnly = false)
{
    public static ExplorerFilter None { get; } = new();

    public bool IsEmpty => string.IsNullOrEmpty(Text) && !AppsOnly && !BoundOnly && !SharedOnly;
}
