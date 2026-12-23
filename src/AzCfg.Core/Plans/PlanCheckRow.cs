using System.Text.Json.Serialization;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Core.Plans;

/// <summary>One row of a plan file compared with Azure now (ADR 0024 D3). Never holds a secret value: a sensitive row has no <see cref="Value"/>.</summary>
public sealed record PlanCheckRow(string Key, ConfigScope Scope, PlanOperation Operation, PlanStatus Status)
{
    [JsonIgnore]
    public ScopedKey Id => new(Scope, Key);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlanReason? Reason { get; init; }

    /// <summary>One sentence for the person: why the row is not ready. Never a value.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Message { get; init; }

    /// <summary>After raising (D2).</summary>
    public bool Sensitive { get; init; }

    /// <summary>The plain value the row writes; <c>null</c> for a sensitive row and for one that still needs input.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    /// <summary>What the target holds now; <c>null</c> when the key is absent. A sensitive row shows only "is a secret".</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ComparisonValue? Current { get; init; }

    /// <summary>The secret that would be written or linked.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SecretName { get; init; }

    /// <summary>Host of the vault of <see cref="SecretName"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Vault { get; init; }

    /// <summary>Whether <see cref="SecretName"/> exists in <see cref="Vault"/> now; <c>null</c> when unknown or without a secret.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? SecretExists { get; init; }

    /// <summary>What applying does with the secret; also set for a row that waits for its value.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SecretAction? SecretAction { get; init; }

    /// <summary>A typed value may be stored as a plain setting (<see cref="PlanInput.Value"/>).</summary>
    public bool CanKeepPlain { get; init; }

    /// <summary>The state this check saw; <see cref="PlanFileRows.PlanAgain"/> makes it the row's new <c>expected</c>.</summary>
    [JsonIgnore]
    public PlanExpected Now { get; init; } = new(false);
}
