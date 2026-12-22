using AzCfg.Cli.Shortcuts;

namespace AzCfg.Cli.Tests.Shortcuts;

public sealed class ShimLocatorTests
{
    private static readonly string Tools = Path.Combine(Path.GetTempPath(), "home", ".dotnet", "tools");

    private static readonly string BinA = Path.Combine(Path.GetTempPath(), "binA");

    private static readonly string BinB = Path.Combine(Path.GetTempPath(), "binB");

    private static ShimLocator Locator(string? path, params string[] existing) =>
        new(Tools, path, windows: false, existing.Contains);

    [Fact]
    public void The_installed_shim_wins_over_PATH()
    {
        var shim = Path.Combine(Tools, "azcfg");
        Assert.Equal(shim, Locator(BinA, shim, Path.Combine(BinA, "azcfg")).Find());
    }

    [Fact]
    public void Without_an_installed_shim_PATH_is_searched_in_order()
    {
        var path = string.Join(Path.PathSeparator, BinA, BinB);
        Assert.Equal(Path.Combine(BinB, "azcfg"), Locator(path, Path.Combine(BinB, "azcfg")).Find());
    }

    [Fact]
    public void A_path_in_the_versioned_store_is_never_a_target()
    {
        var store = Path.Combine(Tools, ".store", "azcfg", "1.6.0", "azcfg", "1.6.0", "tools", "net10.0", "any");
        Assert.Null(Locator(store, Path.Combine(store, "azcfg")).Find());
    }

    [Fact]
    public void Relative_and_empty_PATH_entries_are_ignored_and_nothing_found_is_null()
    {
        Assert.Null(Locator($"bin{Path.PathSeparator}{Path.PathSeparator}", "bin/azcfg").Find());
        Assert.Null(Locator(null).Find());
    }

    [Fact]
    public void Windows_looks_for_the_exe()
    {
        var exe = Path.Combine(Tools, "azcfg.exe");
        Assert.Equal(exe, new ShimLocator(Tools, null, windows: true, p => p == exe).Find());
    }
}
