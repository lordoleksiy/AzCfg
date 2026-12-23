namespace AzCfg.Core.Plans;

/// <summary>Strict JSON reader and writer of <see cref="PlanFile"/> (ADR 0024 D1, D2).</summary>
public static class PlanFileSerializer
{
    /// <summary>Throws <see cref="PlanFileException"/> naming the JSON path or the key, never a value.</summary>
    public static PlanFile Read(string json) => throw new NotImplementedException();

    /// <summary>Indented JSON; throws <see cref="PlanFileException"/> for a value in a sensitive row.</summary>
    public static string Write(PlanFile file) => throw new NotImplementedException();
}
