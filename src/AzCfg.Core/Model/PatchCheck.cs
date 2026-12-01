namespace AzCfg.Core.Model;

/// <summary>Result of <c>IPatchableLocalTarget.CheckPatchAsync</c>; <see cref="Reason"/> (value-free) is set when <see cref="CanPatch"/> is <c>false</c>.</summary>
public sealed record PatchCheck(bool CanPatch, string? Reason = null)
{
    public static PatchCheck Ok { get; } = new(true);

    public static PatchCheck Blocked(string reason) => new(false, reason);
}
