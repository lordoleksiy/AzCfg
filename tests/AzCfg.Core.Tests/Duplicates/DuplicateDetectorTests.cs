using AzCfg.Core.Duplicates;
using AzCfg.Core.Model;

namespace AzCfg.Core.Tests.Duplicates;

/// <summary>ADR 0020 D3: duplicates inside one runtime layer group; environment files are their own groups.</summary>
public class DuplicateDetectorTests
{
    private const string Csproj = "/repo/Api/Api.csproj";

    private static readonly LocalTargetBinding Local = new(LocalTargetKind.AppSettingsLocal, Csproj, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Secrets = new(LocalTargetKind.UserSecrets, Csproj, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Tracked = new(LocalTargetKind.AppSettings, Csproj, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Dev = new(LocalTargetKind.AppSettings, Csproj, LocalFileFormat.NestedJson, "appsettings.Development.json");
    private static readonly LocalTargetBinding Prod = new(LocalTargetKind.AppSettings, Csproj, LocalFileFormat.NestedJson, "appsettings.Production.json");

    private static readonly ProjectBinding Binding = new("/repo", "api", Local, Secrets, new Dictionary<string, Uri>());

    private static DuplicateFile File(LocalTargetBinding target, params string[] keys) =>
        new(target, [.. keys.Select(k => new LocalValue(k, "v-" + target.ResolvedFileName))]);

    [Fact]
    public void Find_KeyInValuesAndSecretsTargets_IsDuplicate()
    {
        var found = DuplicateDetector.Find(Binding, [File(Local, "A", "B"), File(Secrets, "B", "C")]);

        var copies = Assert.Single(found);
        Assert.Equal("B", copies.Key);
        Assert.Equal([Local, Secrets], copies.Copies.Select(c => c.Target));
    }

    [Fact]
    public void Find_TrackedAppSettingsAndLocal_AreOneGroup()
    {
        var found = DuplicateDetector.Find(Binding, [File(Tracked, "A"), File(Local, "A")]);

        Assert.Equal("A", Assert.Single(found).Key);
    }

    [Fact]
    public void Find_EnvironmentFileOverride_IsNotDuplicate() =>
        Assert.Empty(DuplicateDetector.Find(Binding, [File(Tracked, "A"), File(Dev, "A"), File(Local, "B")]));

    [Fact]
    public void Find_TwoEnvironmentFiles_AreNeverCompared() =>
        Assert.Empty(DuplicateDetector.Find(Binding, [File(Dev, "A"), File(Prod, "A")]));

    [Fact]
    public void Find_BoundEnvironmentFile_JoinsTheRuntimeGroup()
    {
        var binding = Binding with { ValuesTarget = Dev };

        var found = DuplicateDetector.Find(binding, [File(Dev, "A"), File(Secrets, "A"), File(Prod, "A")]);

        Assert.Equal([Dev, Secrets], Assert.Single(found).Copies.Select(c => c.Target));
    }

    [Fact]
    public void Find_CaseOnlyDifference_IsNotDuplicate() =>
        Assert.Empty(DuplicateDetector.Find(Binding, [File(Tracked, "Db:Host"), File(Local, "db:host")]));

    [Fact]
    public void Find_MarksSecretsCopies_AndNeverPrintsValues()
    {
        var found = DuplicateDetector.Find(Binding, [File(Local, "A"), File(Secrets, "A")]);

        var copies = Assert.Single(found).Copies;
        Assert.False(copies[0].IsSecret);
        Assert.True(copies[1].IsSecret);
        Assert.DoesNotContain("v-", found[0].ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Find_OrdersByKeyOrdinal_AndKeepsFileOrder()
    {
        var found = DuplicateDetector.Find(Binding, [File(Tracked, "b", "A"), File(Local, "A", "b")]);

        Assert.Equal(["A", "b"], found.Select(f => f.Key));
        Assert.Equal([Tracked, Local], found[0].Copies.Select(c => c.Target));
    }

    [Fact]
    public void GroupOf_EnvironmentFile_IsItsOwn() =>
        Assert.NotEqual(DuplicateDetector.GroupOf(Binding, Dev), DuplicateDetector.GroupOf(Binding, Tracked));
}
