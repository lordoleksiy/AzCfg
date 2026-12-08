namespace AzCfg.Ui.Application.FileLens;

/// <summary>A gutter decoration of the File lens (ADR 0021 D1), in display priority order.</summary>
public enum FileLensBadge
{
    Conflict,
    Duplicate,
    Problem,
    Added,
    Modified,
    Pull,
    Draft,
    Unmanaged,
    Overridden,
    Global,
}
