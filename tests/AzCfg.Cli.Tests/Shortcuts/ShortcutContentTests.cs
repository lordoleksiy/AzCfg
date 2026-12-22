using AzCfg.Cli.Shortcuts;

namespace AzCfg.Cli.Tests.Shortcuts;

public sealed class ShortcutContentTests
{
    [Fact]
    public void Desktop_entry_runs_ui_in_a_terminal()
    {
        var text = ShortcutContent.DesktopEntry("/home/me/.dotnet/tools/azcfg");
        Assert.Equal(
            "[Desktop Entry]\nType=Application\nName=AzCfg\nComment=Local manager for Azure App Configuration and Key Vault\n"
            + "Exec=\"/home/me/.dotnet/tools/azcfg\" ui\nTryExec=/home/me/.dotnet/tools/azcfg\nTerminal=true\nCategories=Development;\n",
            text);
    }

    [Theory]
    [InlineData("/home/my user/azcfg", "\"/home/my user/azcfg\"")]
    [InlineData("/a/\"b\"/azcfg", "\"/a/\\\"b\\\"/azcfg\"")]
    [InlineData("/a/$HOME/`x`", "\"/a/\\$HOME/\\`x\\`\"")]
    [InlineData("/a/100%/azcfg", "\"/a/100%%/azcfg\"")]
    [InlineData("C:\\tools\\azcfg", "\"C:\\\\\\\\tools\\\\\\\\azcfg\"")]
    public void Exec_argument_is_quoted_per_the_desktop_entry_specification(string path, string expected) =>
        Assert.Equal(expected, ShortcutContent.ExecArgument(path));

    [Fact]
    public void A_path_with_a_line_break_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => ShortcutContent.DesktopEntry("/a\nExec=evil"));
        Assert.Throws<InvalidOperationException>(() => ShortcutContent.MacTerminalScript("/a\rb"));
    }

    [Fact]
    public void Info_plist_names_the_launcher_script()
    {
        var plist = ShortcutContent.InfoPlist();
        Assert.Contains("<key>CFBundleExecutable</key>\n    <string>AzCfg</string>", plist);
        Assert.Contains("<string>dev.azcfg.ui</string>", plist);
        Assert.Contains("<string>APPL</string>", plist);
        System.Xml.Linq.XDocument.Parse(plist.Replace("<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">", ""));
    }

    [Theory]
    [InlineData("/Users/me/.dotnet/tools/azcfg", "#!/bin/sh\nexec '/Users/me/.dotnet/tools/azcfg' ui\n")]
    [InlineData("/Users/my user/azcfg", "#!/bin/sh\nexec '/Users/my user/azcfg' ui\n")]
    [InlineData("/Users/o'neil/azcfg", "#!/bin/sh\nexec '/Users/o'\\''neil/azcfg' ui\n")]
    [InlineData("/Users/$x/`y`/azcfg", "#!/bin/sh\nexec '/Users/$x/`y`/azcfg' ui\n")]
    public void Mac_terminal_script_single_quotes_the_path(string path, string expected) =>
        Assert.Equal(expected, ShortcutContent.MacTerminalScript(path));
}
