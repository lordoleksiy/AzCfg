namespace AzCfg.Core.Plans;

/// <summary>A plan file that cannot be used: malformed, another version, another store or service. The message never holds a value from the file.</summary>
public sealed class PlanFileException(string message, Exception? innerException = null) : Exception(message, innerException);
