using AzCfg.Core.Model;

namespace AzCfg.Core.Tests.Model;

/// <summary>ADR 0020 D2: bound files with their roles, other existing appsettings*.json included, per-user overrides.</summary>
public class ProjectFileSetBuilderTests
{
    private const string Csproj = "/repo/Api/Api.csproj";
    private const string Dir = "/repo/Api/";

    private static readonly LocalTargetBinding Local = new(LocalTargetKind.AppSettingsLocal, Csproj, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Secrets = new(LocalTargetKind.UserSecrets, Csproj, LocalFileFormat.NestedJson);

    private static readonly ProjectBinding Binding = new("/repo", "api", Local, Secrets, new Dictionary<string, Uri>());

    private static readonly ConfigFileInfo[] Scanned =
    [
        new(Dir + "appsettings.json", ConfigFileKind.AppSettings, null, true),
        new(Dir + "appsettings.Development.json", ConfigFileKind.AppSettingsEnvironment, "Development", true),
        new(Dir + "appsettings.local.json", ConfigFileKind.AppSettingsLocal, null, true),
        new(Dir + "local.settings.json", ConfigFileKind.LocalSettings, null, true),
        new("/home/u/secrets.json", ConfigFileKind.UserSecrets, null, false),
        new("/repo/azcfg.json", ConfigFileKind.Manifest, null, true),
    ];

    private static string Names(ProjectFileSet set, ProjectFileRole role) =>
        string.Join(",", set.Files.Where(f => f.Role == role).Select(f => f.Target.ResolvedFileName));

    [Fact]
    public void Build_Default_BoundFilesFirstThenOtherAppSettingsIncluded()
    {
        var set = ProjectFileSetBuilder.Build(Binding, Scanned);

        Assert.True(set.IsDefault);
        Assert.Equal(["appsettings.local.json", "secrets.json", "appsettings.json", "appsettings.Development.json"], set.Files.Select(f => f.Target.ResolvedFileName));
        Assert.Equal("appsettings.local.json", Names(set, ProjectFileRole.ValuesTarget));
        Assert.Equal("secrets.json", Names(set, ProjectFileRole.SecretsTarget));
        Assert.Equal("appsettings.json,appsettings.Development.json", Names(set, ProjectFileRole.Included));
    }

    [Fact]
    public void Build_BoundFilesKnowWhetherTheyExist()
    {
        var set = ProjectFileSetBuilder.Build(Binding, Scanned);

        Assert.True(set.Files[0].Exists);
        Assert.False(set.Files[1].Exists);
    }

    [Fact]
    public void Build_LocalSettingsAndManifestAreOnlyListedWhenBound()
    {
        var functions = new LocalTargetBinding(LocalTargetKind.LocalSettings, Csproj, LocalFileFormat.FlatDictionary);

        var set = ProjectFileSetBuilder.Build(Binding with { ValuesTarget = functions, SecretsTarget = functions }, Scanned);

        Assert.Equal("local.settings.json", Names(set, ProjectFileRole.ValuesTarget));
        Assert.Equal("", Names(set, ProjectFileRole.SecretsTarget));
        Assert.Equal(1, set.Files.Count(f => f.Target.Kind == LocalTargetKind.LocalSettings));
    }

    [Fact]
    public void Build_BoundAppSettingsIsNotListedTwice()
    {
        var tracked = new LocalTargetBinding(LocalTargetKind.AppSettings, Csproj, LocalFileFormat.NestedJson);

        var set = ProjectFileSetBuilder.Build(Binding with { ValuesTarget = tracked }, Scanned);

        Assert.Equal(1, set.Files.Count(f => f.Target.ResolvedFileName == "appsettings.json"));
        Assert.Equal("appsettings.json", Names(set, ProjectFileRole.ValuesTarget));
    }

    [Fact]
    public void Build_Override_ExcludesAndIncludes()
    {
        var binding = Binding with { FileSet = [new("appsettings.Development.json", false), new("APPSETTINGS.json", true)] };

        var set = ProjectFileSetBuilder.Build(binding, Scanned);

        Assert.False(set.IsDefault);
        Assert.Equal("appsettings.Development.json", Names(set, ProjectFileRole.Excluded));
        Assert.Equal("appsettings.json", Names(set, ProjectFileRole.Included));
    }

    [Fact]
    public void Build_OverrideOfBoundOrUnknownFile_IsIgnored()
    {
        var binding = Binding with { FileSet = [new("appsettings.local.json", false), new("appsettings.Nope.json", false)] };

        var set = ProjectFileSetBuilder.Build(binding, Scanned);

        Assert.Equal("appsettings.local.json", Names(set, ProjectFileRole.ValuesTarget));
        Assert.Equal("", Names(set, ProjectFileRole.Excluded));
    }

    [Fact]
    public void Build_NoScan_ListsOnlyBoundFilesAsMissing()
    {
        var set = ProjectFileSetBuilder.Build(Binding, []);

        Assert.All(set.Files, f => Assert.False(f.Exists));
        Assert.Equal(2, set.Files.Count);
    }
}
