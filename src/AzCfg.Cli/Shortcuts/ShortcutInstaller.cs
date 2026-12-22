namespace AzCfg.Cli.Shortcuts;

/// <summary>
/// Per-user launch shortcut that runs <c>azcfg ui</c> from the user's home (ADR 0023 D10): no administrator rights, no autostart.
/// <paramref name="findTarget"/> returns the tool shim (<see cref="ShimLocator"/>) or <c>null</c>.
/// </summary>
public sealed class ShortcutInstaller(ShortcutFolders folders, Func<string?> findTarget, IShellLinkWriter linkWriter) : IShortcutInstaller
{
    public const string MissingShimMessage =
        "Cannot find the installed azcfg tool (~/.dotnet/tools/azcfg or one on PATH). Install it with `dotnet tool install -g AzCfg`, then run this again.";

    public static ShortcutInstaller Current() =>
        new(ShortcutFolders.Current(), ShimLocator.Current().Find, OperatingSystem.IsWindows() ? new WScriptShellLinkWriter() : new NoShellLinkWriter());

    public ShortcutResult Install()
    {
        var target = findTarget() ?? throw new InvalidOperationException(MissingShimMessage);
        var paths = folders.Paths;
        switch (folders.Platform)
        {
            case ShortcutPlatform.Windows:
                foreach (var path in paths)
                {
                    linkWriter.Write(path, target, "ui", folders.Home, "AzCfg local web UI");
                }

                break;
            case ShortcutPlatform.MacOS:
                WriteBundle(paths[0], target);
                break;
            default:
                Directory.CreateDirectory(Path.GetDirectoryName(paths[0])!);
                File.WriteAllText(paths[0], ShortcutContent.DesktopEntry(target));
                break;
        }

        return new ShortcutResult(ShortcutAction.Installed, paths);
    }

    public ShortcutResult Remove()
    {
        var removed = new List<string>();
        foreach (var path in folders.Paths)
        {
            if (Directory.Exists(path) && folders.Platform == ShortcutPlatform.MacOS)
            {
                // only a bundle of ours: never delete a folder that merely has the same name
                if (File.Exists(Path.Combine(path, "Contents", "Info.plist")))
                {
                    Directory.Delete(path, recursive: true);
                    removed.Add(path);
                }
            }
            else if (File.Exists(path))
            {
                File.Delete(path);
                removed.Add(path);
            }
        }

        return new ShortcutResult(removed.Count > 0 ? ShortcutAction.Removed : ShortcutAction.NotInstalled, removed);
    }

    private static void WriteBundle(string bundle, string target)
    {
        var macOs = Path.Combine(bundle, "Contents", "MacOS");
        Directory.CreateDirectory(macOs);
        File.WriteAllText(Path.Combine(bundle, "Contents", "Info.plist"), ShortcutContent.InfoPlist());
        WriteScript(Path.Combine(macOs, ShortcutContent.BundleExecutable), ShortcutContent.MacLauncher());
        WriteScript(Path.Combine(macOs, ShortcutContent.TerminalScript), ShortcutContent.MacTerminalScript(target));
    }

    private static void WriteScript(string path, string content)
    {
        File.WriteAllText(path, content);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }
}
