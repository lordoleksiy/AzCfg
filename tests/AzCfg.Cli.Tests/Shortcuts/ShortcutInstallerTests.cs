using AzCfg.Cli.Shortcuts;

namespace AzCfg.Cli.Tests.Shortcuts;

public sealed class ShortcutInstallerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "azcfg-shortcut-tests", Guid.NewGuid().ToString("N"));

    private sealed class RecordingLinkWriter : IShellLinkWriter
    {
        public List<(string Link, string Target, string Arguments, string WorkingDirectory)> Written { get; } = [];

        public void Write(string linkPath, string target, string arguments, string workingDirectory, string description)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
            File.WriteAllText(linkPath, "lnk");
            Written.Add((linkPath, target, arguments, workingDirectory));
        }
    }

    private ShortcutFolders Folders(ShortcutPlatform platform, string? xdg = null) =>
        new(platform, Path.Combine(_root, "home"), Path.Combine(_root, "start", "Programs"), Path.Combine(_root, "desktop"), xdg);

    private static ShortcutInstaller Installer(ShortcutFolders folders, string? target, RecordingLinkWriter? writer = null) =>
        new(folders, () => target, writer ?? new RecordingLinkWriter());

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Windows_writes_a_link_in_the_Start_menu_and_on_the_desktop_starting_in_the_home_folder()
    {
        var writer = new RecordingLinkWriter();
        var folders = Folders(ShortcutPlatform.Windows);

        var result = Installer(folders, @"C:\Users\me\.dotnet\tools\azcfg.exe", writer).Install();

        Assert.Equal(ShortcutAction.Installed, result.Action);
        Assert.Equal([Path.Combine(_root, "start", "Programs", "AzCfg.lnk"), Path.Combine(_root, "desktop", "AzCfg.lnk")], result.Paths);
        Assert.All(writer.Written, w => Assert.Equal((@"C:\Users\me\.dotnet\tools\azcfg.exe", "ui", folders.Home), (w.Target, w.Arguments, w.WorkingDirectory)));
        Assert.All(result.Paths, p => Assert.True(File.Exists(p)));
    }

    [Fact]
    public void Linux_writes_the_desktop_entry_under_the_default_data_folder()
    {
        var result = Installer(Folders(ShortcutPlatform.Linux), "/home/my user/.dotnet/tools/azcfg").Install();

        var path = Assert.Single(result.Paths);
        Assert.Equal(Path.Combine(_root, "home", ".local", "share", "applications", "azcfg.desktop"), path);
        var text = File.ReadAllText(path);
        Assert.Contains("Exec=\"/home/my user/.dotnet/tools/azcfg\" ui\n", text);
        Assert.Contains("Terminal=true", text);
    }

    [Fact]
    public void Linux_respects_an_absolute_XDG_DATA_HOME_and_ignores_a_relative_one()
    {
        var xdg = Path.Combine(_root, "xdg");
        Assert.Equal(Path.Combine(xdg, "applications", "azcfg.desktop"), Assert.Single(Installer(Folders(ShortcutPlatform.Linux, xdg), "/t/azcfg").Install().Paths));
        Assert.Contains(Path.Combine(".local", "share"), Assert.Single(Installer(Folders(ShortcutPlatform.Linux, "relative"), "/t/azcfg").Install().Paths));
    }

    [Fact]
    public void Mac_writes_a_bundle_with_plist_and_an_executable_launcher()
    {
        var result = Installer(Folders(ShortcutPlatform.MacOS), "/Users/o'neil/.dotnet/tools/azcfg").Install();

        var bundle = Assert.Single(result.Paths);
        Assert.Equal(Path.Combine(_root, "home", "Applications", "AzCfg.app"), bundle);
        Assert.Equal(ShortcutContent.InfoPlist(), File.ReadAllText(Path.Combine(bundle, "Contents", "Info.plist")));
        var launcher = Path.Combine(bundle, "Contents", "MacOS", "AzCfg");
        Assert.Equal("#!/bin/sh\nexec /usr/bin/open -a Terminal \"$(dirname \"$0\")/azcfg-ui.command\"\n", File.ReadAllText(launcher));
        var script = Path.Combine(bundle, "Contents", "MacOS", "azcfg-ui.command");
        Assert.Equal("#!/bin/sh\nexec '/Users/o'\\''neil/.dotnet/tools/azcfg' ui\n", File.ReadAllText(script));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute, File.GetUnixFileMode(launcher));
        }
    }

    [Theory]
    [InlineData(ShortcutPlatform.Windows)]
    [InlineData(ShortcutPlatform.Linux)]
    [InlineData(ShortcutPlatform.MacOS)]
    public void Installing_again_overwrites_and_removing_deletes_then_removing_again_is_success(ShortcutPlatform platform)
    {
        var folders = Folders(platform);
        Installer(folders, "/old/azcfg").Install();
        var result = Installer(folders, "/new/azcfg").Install();
        Assert.All(result.Paths, p => Assert.True(File.Exists(p) || Directory.Exists(p)));

        var removed = Installer(folders, null).Remove();
        Assert.Equal(ShortcutAction.Removed, removed.Action);
        Assert.Equal(result.Paths, removed.Paths);
        Assert.All(result.Paths, p => Assert.False(File.Exists(p) || Directory.Exists(p)));

        var again = Installer(folders, null).Remove();
        Assert.Equal(ShortcutAction.NotInstalled, again.Action);
        Assert.Empty(again.Paths);
    }

    [Fact]
    public void Remove_does_not_delete_a_folder_that_only_has_the_bundle_name()
    {
        var folders = Folders(ShortcutPlatform.MacOS);
        var foreign = Path.Combine(_root, "home", "Applications", "AzCfg.app");
        Directory.CreateDirectory(foreign);

        Assert.Equal(ShortcutAction.NotInstalled, Installer(folders, null).Remove().Action);
        Assert.True(Directory.Exists(foreign));
    }

    [Fact]
    public void A_missing_shim_fails_with_the_install_hint_and_writes_nothing()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Installer(Folders(ShortcutPlatform.Linux), null).Install());
        Assert.Contains("dotnet tool install -g AzCfg", ex.Message);
        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public void Windows_link_has_the_target_and_survives_a_real_roundtrip()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // .lnk exists on Windows only; the writer is exercised in a temp folder, never the real Start menu or desktop
        }

        WindowsRoundtrip();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void WindowsRoundtrip()
    {
        var target = Path.Combine(_root, "tools", "azcfg.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, "x");
        var installer = new ShortcutInstaller(Folders(ShortcutPlatform.Windows), () => target, new WScriptShellLinkWriter());

        var paths = installer.Install().Paths;

        Assert.All(paths, p => Assert.Equal(target, WScriptShellLinkWriter.ReadTarget(p)));
    }
}
