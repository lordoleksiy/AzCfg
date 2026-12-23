using AzCfg.Core.Model;

namespace AzCfg.Ui.Features.Compare;

/// <summary>The environments chosen in <see cref="PromoteDialog"/>.</summary>
public sealed record PromoteChoice(ConfigEnvironment Source, ConfigEnvironment Target);
