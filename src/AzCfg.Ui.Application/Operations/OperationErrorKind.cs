namespace AzCfg.Ui.Application.Operations;

public enum OperationErrorKind
{
    Auth,
    Forbidden,
    NotFound,
    PreconditionFailed,
    Network,
    Validation,
    Other,

    /// <summary>A local file changed outside azcfg since it was read (ADR 0019 D3); Reload re-reads it.</summary>
    LocalFileChanged,
}
