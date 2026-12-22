namespace AzCfg.Ui.Application.Map;

/// <summary>The flat list for the current selection and filters: headers and the rows of expanded groups.</summary>
public sealed record MapListing(IReadOnlyList<MapListItem> Items, int GroupCount, int MatchedRows);
