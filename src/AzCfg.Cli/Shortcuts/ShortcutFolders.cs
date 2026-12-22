namespace AzCfg.Cli.Shortcuts;

/// <summary>
/// Where the shortcuts of a platform live; every folder is injectable so tests never touch the real Start menu, desktop or home.
/// <see cref="XdgDataHome"/> is used only when it is an absolute path (as the XDG specification requires).
/// </summary>
public sealed record ShortcutFolders(ShortcutPlatform Platform, string Home, string StartMenuPrograms, string Desktop, string? XdgDataHome = null)
{
    public const string LinkName = "AzCfg.lnk";

    public const string DesktopFileName = "azcfg.desktop";

    public const string BundleName = "AzCfg.app";

    /// <summary>The folders of the current user and OS.</summary>
    public static ShortcutFolders Current() => new(
        OperatingSystem.IsWindows() ? ShortcutPlatform.Windows : OperatingSystem.IsMacOS() ? ShortcutPlatform.MacOS : ShortcutPlatform.Linux,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetEnvironmentVariable("XDG_DATA_HOME"));

    /// <summary>The files or the bundle this platform's shortcut consists of.</summary>
    public IReadOnlyList<string> Paths => Platform switch
    {
        ShortcutPlatform.Windows => [Path.Combine(StartMenuPrograms, LinkName), Path.Combine(Desktop, LinkName)],
        ShortcutPlatform.MacOS => [Path.Combine(Home, "Applications", BundleName)],
        _ => [Path.Combine(DataHome, "applications", DesktopFileName)],
    };

    private string DataHome => XdgDataHome is { Length: > 0 } x && Path.IsPathRooted(x) ? x : Path.Combine(Home, ".local", "share");
}
