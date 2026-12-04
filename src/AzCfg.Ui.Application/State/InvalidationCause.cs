namespace AzCfg.Ui.Application.State;

/// <summary>Why a <see cref="ProjectSession"/> drops cached view data (ADR 0019); drafts survive every cause.</summary>
public enum InvalidationCause
{
    /// <summary>A local file was written: local values, diff and layers are stale; the remote configuration is reused.</summary>
    LocalWrite,

    /// <summary>Azure was written (push, migrate, KV): everything except the local layers is stale.</summary>
    RemoteWrite,

    /// <summary>The binding changed: everything is stale.</summary>
    Binding,

    /// <summary>The user asked for a refresh: everything is stale.</summary>
    Refresh,
}
