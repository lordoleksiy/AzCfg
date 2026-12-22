namespace AzCfg.Ui.Application.Map;

/// <summary>
/// Filters of the environment map, combinable (ADR 0023 D9): <see cref="Differences"/> and <see cref="Missing"/> together show rows
/// matching either; <see cref="Secrets"/> and <see cref="Text"/> narrow the result further. <see cref="Text"/> matches the key or the
/// service name, ignoring case.
/// </summary>
public sealed record MapFilters(bool Differences = false, bool Missing = false, bool Secrets = false, string? Text = null)
{
    public bool IsActive => Differences || Missing || Secrets || !string.IsNullOrWhiteSpace(Text);
}
