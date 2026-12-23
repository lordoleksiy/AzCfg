using AzCfg.Core.Model;

namespace AzCfg.Cli.Commands;

/// <summary>The project, the person's environments and the environment a plan file targets (ADR 0024).</summary>
public sealed record PlanFileContext(ProjectBinding Binding, IReadOnlyList<ConfigEnvironment> Environments, ConfigEnvironment Target);
