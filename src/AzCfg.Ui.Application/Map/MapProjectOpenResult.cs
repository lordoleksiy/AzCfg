namespace AzCfg.Ui.Application.Map;

/// <summary>The outcome of <see cref="MapProjectOpener.OpenAsync"/>: opened, or why not (a message without values).</summary>
public sealed record MapProjectOpenResult(bool Opened, string? Error = null);
