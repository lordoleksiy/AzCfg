using AzCfg.Core.Duplicates;
using AzCfg.Core.Model;

namespace AzCfg.Core.Tests.Duplicates;

/// <summary>ADR 0020 D3: destination first, removals after; a secret never goes into a tracked file.</summary>
public class DuplicatePlannerTests
{
    private const string Csproj = "/repo/Api/Api.csproj";

    private static readonly LocalTargetBinding Local = new(LocalTargetKind.AppSettingsLocal, Csproj, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Secrets = new(LocalTargetKind.UserSecrets, Csproj, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Tracked = new(LocalTargetKind.AppSettings, Csproj, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Dev = new(LocalTargetKind.AppSettings, Csproj, LocalFileFormat.NestedJson, "appsettings.Development.json");

    private static LocalCopy Copy(LocalTargetBinding target, string value, bool secret = false) =>
        new(target, new LocalValue("Db:Host", value, ConfigScope.Global), secret);

    private static LocalCopies Copies(params LocalCopy[] copies) => new("Db:Host", copies);

    [Fact]
    public void Plan_KeepThisCopy_RemovesFromEveryOtherFile()
    {
        var plan = DuplicatePlanner.Plan(Copies(Copy(Tracked, "a"), Copy(Local, "b"), Copy(Secrets, "c", true)), new("Db:Host", Local, Local));

        Assert.Equal([Tracked, Secrets], plan.Select(p => p.Target));
        Assert.All(plan, p =>
        {
            Assert.Empty(p.Patch.Set);
            Assert.Equal(["Db:Host"], p.Patch.Remove);
        });
    }

    [Fact]
    public void Plan_MoveToOtherCopy_SetsDestinationFirstThenRemovesTheRest()
    {
        var plan = DuplicatePlanner.Plan(Copies(Copy(Tracked, "a"), Copy(Local, "b"), Copy(Secrets, "c", true)), new("Db:Host", Local, Tracked));

        Assert.Equal([Tracked, Local, Secrets], plan.Select(p => p.Target));
        var set = Assert.Single(plan[0].Patch.Set);
        Assert.Equal(("Db:Host", "b", ConfigScope.Global), (set.Key, set.Value, set.Scope));
        Assert.Empty(plan[0].Patch.Remove);
        Assert.All(plan.Skip(1), p => Assert.Empty(p.Patch.Set));
    }

    [Fact]
    public void Plan_MoveToFileWithoutACopy_SetsItWhenInGroupFiles()
    {
        var plan = DuplicatePlanner.Plan(Copies(Copy(Local, "b"), Copy(Secrets, "c", true)), new("Db:Host", Local, Tracked), [Tracked, Local, Secrets]);

        Assert.Equal([Tracked, Local, Secrets], plan.Select(p => p.Target));
    }

    [Fact]
    public void Plan_DestinationOutsideTheGroup_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            DuplicatePlanner.Plan(Copies(Copy(Local, "b"), Copy(Secrets, "c", true)), new("Db:Host", Local, Dev), [Local, Secrets, Tracked]));
        Assert.Throws<InvalidOperationException>(() =>
            DuplicatePlanner.Plan(Copies(Copy(Local, "b"), Copy(Secrets, "c", true)), new("Db:Host", Local, Dev)));
    }

    [Fact]
    public void Plan_SecretCopyIntoTrackedFile_Throws() =>
        Assert.Throws<InvalidOperationException>(() =>
            DuplicatePlanner.Plan(Copies(Copy(Tracked, "a"), Copy(Secrets, "c", true)), new("Db:Host", Secrets, Tracked)));

    [Fact]
    public void Plan_KeepSecretCopyWhereItIs_IsAllowed()
    {
        var plan = DuplicatePlanner.Plan(Copies(Copy(Tracked, "a"), Copy(Secrets, "c", true)), new("Db:Host", Secrets, Secrets));

        Assert.Equal(Tracked, Assert.Single(plan).Target);
    }

    [Fact]
    public void Plan_SourceNotACopy_Throws() =>
        Assert.Throws<InvalidOperationException>(() =>
            DuplicatePlanner.Plan(Copies(Copy(Tracked, "a"), Copy(Local, "b")), new("Db:Host", Secrets, Local)));

    [Fact]
    public void Plan_OtherKey_Throws() =>
        Assert.Throws<InvalidOperationException>(() =>
            DuplicatePlanner.Plan(Copies(Copy(Tracked, "a"), Copy(Local, "b")), new("Other", Local, Local)));

    [Fact]
    public void Plan_NeverPrintsValues()
    {
        var plan = DuplicatePlanner.Plan(Copies(Copy(Tracked, "TOPSECRET"), Copy(Local, "b")), new("Db:Host", Tracked, Local));

        Assert.DoesNotContain("TOPSECRET", string.Concat(plan.Select(p => p.ToString())), StringComparison.Ordinal);
    }
}
