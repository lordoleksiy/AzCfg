using AzCfg.Core.Mapping;
using AzCfg.Core.Model;

namespace AzCfg.Core.Plans;

/// <summary>One change of a <see cref="PlanFile"/>, identified by <see cref="Id"/> (ADR 0024 D1).</summary>
public sealed record PlanFileRow(string Key, ConfigScope Scope, PlanOperation Operation, PlanExpected Expected)
{
    public ScopedKey Id => new(Scope, Key);

    /// <summary>The plain value to set; <c>null</c> = a person has to give it. Always <c>null</c> for a sensitive row.</summary>
    public string? Value { get; init; }

    /// <summary>As the file says; azcfg only raises it (D2).</summary>
    public bool Sensitive { get; init; }

    /// <summary>The secret to write or to link; a name, never a URI.</summary>
    public string? SecretName { get; init; }

    /// <summary>Host of the secret's vault.</summary>
    public string? Vault { get; init; }

    /// <summary>ETag of the source setting when the plan was made.</summary>
    public string? SourceETag { get; init; }

    /// <summary>Written for the reader of the file; ignored on input.</summary>
    public PlanStatus? Status { get; init; }

    /// <summary>Written for the reader of the file; ignored on input.</summary>
    public PlanReason? Reason { get; init; }
}
