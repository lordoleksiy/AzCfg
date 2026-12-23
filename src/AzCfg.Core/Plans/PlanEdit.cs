using AzCfg.Core.Mapping;

namespace AzCfg.Core.Plans;

/// <summary>One requested edit for <see cref="IPlanFileService.CreateEditAsync"/> (ADR 0024 D5).</summary>
public abstract record PlanEdit(ScopedKey Id)
{
    /// <summary><paramref name="Value"/> = <c>null</c> when the value is not known yet; dropped for a sensitive key.</summary>
    public sealed record Set(ScopedKey Id, string? Value) : PlanEdit(Id);

    public sealed record Delete(ScopedKey Id) : PlanEdit(Id);

    public sealed record Reference(ScopedKey Id, string SecretName) : PlanEdit(Id);
}
