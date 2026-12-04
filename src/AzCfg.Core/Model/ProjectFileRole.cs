namespace AzCfg.Core.Model;

/// <summary>The role of a local file in a project's file set (ADR 0020 D2).</summary>
public enum ProjectFileRole
{
    /// <summary>The bound values target; synced with Azure.</summary>
    ValuesTarget,

    /// <summary>The bound secrets target; synced with Azure.</summary>
    SecretsTarget,

    /// <summary>Read and shown, never synced; written only to resolve duplicates.</summary>
    Included,

    /// <summary>Not read by azcfg.</summary>
    Excluded,
}
