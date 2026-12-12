using AzCfg.Ui.Hosting;

namespace AzCfg.Ui.Tests.Hosting;

/// <summary>1.4.1: the login URL opens as an app window of Edge or Chrome when one is installed, else in the default browser.</summary>
public sealed class AppWindowBrowserTests
{
    private static readonly Dictionary<string, string?> WindowsEnv = new()
    {
        ["ProgramFiles"] = @"C:\Program Files",
        ["ProgramFiles(x86)"] = @"C:\Program Files (x86)",
        ["LOCALAPPDATA"] = @"C:\Users\me\AppData\Local",
    };

    [Fact]
    public void Windows_PrefersEdge()
    {
        var edge = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe";
        var chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";

        var found = AppWindowBrowser.Find(AppWindowBrowser.Platform.Windows, p => p == edge || p == chrome, n => WindowsEnv.GetValueOrDefault(n));

        Assert.Equal(edge, found);
    }

    [Fact]
    public void Windows_FallsBackToAPerUserChrome()
    {
        var chrome = @"C:\Users\me\AppData\Local\Google\Chrome\Application\chrome.exe";

        Assert.Equal(chrome, AppWindowBrowser.Find(AppWindowBrowser.Platform.Windows, p => p == chrome, n => WindowsEnv.GetValueOrDefault(n)));
    }

    [Fact]
    public void MacOs_FindsTheAppBundleBinary()
    {
        var chrome = "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome";

        Assert.Equal(chrome, AppWindowBrowser.Find(AppWindowBrowser.Platform.MacOs, p => p == chrome, _ => null));
    }

    [Fact]
    public void Linux_SearchesThePath()
    {
        var chromium = Path.Combine("/usr/bin", "chromium");

        Assert.Equal(chromium, AppWindowBrowser.Find(AppWindowBrowser.Platform.Linux, p => p == chromium, n => n == "PATH" ? $"/opt/bin{Path.PathSeparator}/usr/bin" : null));
    }

    [Fact]
    public void NoneInstalled_IsNull() =>
        Assert.Null(AppWindowBrowser.Find(AppWindowBrowser.Platform.Windows, _ => false, n => WindowsEnv.GetValueOrDefault(n)));

    [Fact]
    public void Arguments_OpenTheUrlAsAnAppWindow() =>
        Assert.Equal(["--app=http://127.0.0.1:5000/login?t=x"], AppWindowBrowser.Arguments("http://127.0.0.1:5000/login?t=x"));
}
