using AzCfg.Core.Sync;

namespace AzCfg.Ui.Application.Configuration;

public sealed record CompareRow(string Key, CompareResult Result, CompareCell? Left, CompareCell? Right)
{
    /// <summary>Both sides reference the same secret in the same vault (ADR 0024 D8): a hint, not a problem.</summary>
    public bool SameSecret { get; init; }

    /// <summary>Only after <c>Compare secret values</c> (<see cref="ComparisonView.SecretValuesCompared"/>), for a key that is a secret on both sides; never a value.</summary>
    public SecretValueComparison? SecretValues { get; init; }
}
