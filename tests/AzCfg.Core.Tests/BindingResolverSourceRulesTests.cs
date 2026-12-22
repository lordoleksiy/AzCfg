namespace AzCfg.Core.Tests;

/// <summary>ADR 0013 amendment 3: one binding resolver. Only <c>BindingLookup</c>, the port and its implementations call <c>LoadBindingAsync(</c>.</summary>
public sealed class BindingResolverSourceRulesTests
{
    private static readonly string[] Allowed =
    [
        "BindingLookup.cs",
        "IUserStateStore.cs",
        "JsonUserStateStore.cs",
        "InMemoryUserStateStore.cs",
    ];

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AzCfg.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("AzCfg.slnx not found above the test binaries.");
    }

    [Fact]
    public void LoadBindingAsync_IsCalledOnlyByTheResolverAndTheStores()
    {
        var src = Path.Combine(FindRoot(), "src");
        var offenders = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => !Allowed.Contains(Path.GetFileName(f)))
            .Where(f => File.ReadAllText(f).Contains("LoadBindingAsync(", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(src, f))
            .ToList();

        Assert.Empty(offenders);
    }
}
