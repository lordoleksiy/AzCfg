namespace AzCfg.Core.Migration;

/// <summary>Result of <c>MigrationPlanner</c>: every app setting classified, ordered by remote then key; <see cref="Hints"/> are fixed advice lines.</summary>
public sealed record MigrationProposal(string Environment, IReadOnlyList<MigrationItem> Items, IReadOnlyList<string> Hints);
