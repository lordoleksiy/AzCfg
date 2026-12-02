namespace AzCfg.Core.Health;

/// <summary>
/// How serious a <see cref="HealthFinding"/> is: errors fail <c>status --check</c>, warnings and info do not. Numeric values
/// order by seriousness (<see cref="Info"/> lowest) and keep the pre-0.9.0 values of <see cref="Warning"/>/<see cref="Error"/>.
/// </summary>
public enum HealthSeverity
{
    /// <summary>A suggestion, e.g. a binding that differs from the conventions (ADR 0017 D7).</summary>
    Info = -1,

    Warning = 0,

    Error = 1,
}
