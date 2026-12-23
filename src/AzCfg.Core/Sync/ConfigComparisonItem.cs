using System.Text.Json.Serialization;

namespace AzCfg.Core.Sync;

/// <summary>One key of a comparison. <c>Left</c>/<c>Right</c> are null when the key is absent on that side.</summary>
public sealed record ConfigComparisonItem(string Key, ComparisonKind Kind, ComparisonValue? Left, ComparisonValue? Right)
{
    /// <summary>Both sides reference the same secret in the same vault (ADR 0024 D8).</summary>
    public bool SameSecret { get; init; }

    /// <summary>Only with <see cref="CompareOptions.SecretValues"/>, for a key that is a secret in both environments.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SecretValueComparison? SecretValues { get; init; }
}
