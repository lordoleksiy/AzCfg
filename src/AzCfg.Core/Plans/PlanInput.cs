using AzCfg.Core.Model;

namespace AzCfg.Core.Plans;

/// <summary>What the person gave for a row; kept in memory only, never written to the file (ADR 0024 D3).</summary>
public abstract record PlanInput
{
    /// <summary>
    /// A typed value of a <c>set</c> row without one, or of a <c>reference</c> row (the secret is then written). <paramref name="KeepPlain"/> stores
    /// the value of a key that is sensitive only by its name (<see cref="PlanCheckRow.CanKeepPlain"/>) as a plain setting instead.
    /// </summary>
    public sealed record Value(SecretString Text, bool KeepPlain = false) : PlanInput;

    /// <summary>Link a sensitive <c>set</c> or a <c>reference</c> row to the existing secret <paramref name="SecretName"/> of the resolved vault instead.</summary>
    public sealed record Link(string SecretName) : PlanInput;
}
