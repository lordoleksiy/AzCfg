namespace AzCfg.Ui.Application.Map;

/// <summary>The selected row of the map: the service name and the key; <see cref="Column"/> is the clicked column, or -1 for the row.</summary>
public sealed record MapSelection(string Service, string Key, int Column = -1);
