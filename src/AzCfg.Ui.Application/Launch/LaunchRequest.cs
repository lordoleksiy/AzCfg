namespace AzCfg.Ui.Application.Launch;

/// <summary>
/// What one <c>azcfg ui [PATH]</c> launch opens (1.4.1): the folder <paramref name="Path"/>, or the last workspace when <c>null</c>.
/// <paramref name="From"/> is the launch path when it lies inside <paramref name="Path"/> (a subfolder of a project); it picks the project.
/// <paramref name="Review"/> is the full path of the plan file of <c>azcfg ui --review FILE</c> (ADR 0024 D7): it opens the Review plan tab.
/// </summary>
public sealed record LaunchRequest(string? Path, string? From = null, string? Review = null);
