namespace AzCfg.Cli.Shortcuts;

/// <summary>The <c>--json</c> result of the shortcut options: the action and the paths created or removed.</summary>
public sealed record ShortcutResult(ShortcutAction Action, IReadOnlyList<string> Paths);
