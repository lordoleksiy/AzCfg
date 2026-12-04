using AzCfg.Core.Duplicates;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Sync;
using Bunit;
using static AzCfg.Ui.Tests.Features.Browse.BrowseFixtures;

namespace AzCfg.Ui.Tests.Features.Browse;

/// <summary>ADR 0020 in Browse: row markers, the Sync and Files inspector sections, conflict and duplicate actions. Values stay masked.</summary>
public sealed class BrowseKeyModelTests : BrowseContext
{
    private static readonly LocalTargetBinding Local = new(LocalTargetKind.AppSettingsLocal, ProjectId, LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Tracked = new(LocalTargetKind.AppSettings, ProjectId, LocalFileFormat.NestedJson);

    private static LocalCopies Copies(string key, bool secretInSecrets = false) =>
        new(key, [new LocalCopy(Local, new LocalValue(key, "plain-1"), false, 7), new LocalCopy(Target, new LocalValue(key, Sentinel), secretInSecrets, null)]);

    [Fact]
    public void Tree_UnmanagedOverriddenCaseProblemAndDuplicate_ShowMarkers()
    {
        var cut = RenderBrowse(Seed(
        [
            Plain("A:Plain", "1", "1") with { IsUnmanaged = true },
            Plain("B:Over", "1", "1") with { OverriddenBy = "appsettings.Production.json" },
            Plain("C:Case", "1", "1") with { CaseMismatch = "c:case" },
            Plain("D:Prob", "1", "1") with { HasProblem = true },
            Plain("E:Dup", "1", "1") with { Copies = Copies("E:Dup") },
            Plain("F:None", "1", "1"),
        ]));

        Assert.NotEmpty(cut.FindAll("[data-path=\"A:Plain\"] .az-browse-unmanaged"));
        Assert.Equal("Overridden at runtime by appsettings.Production.json", cut.Find("[data-path=\"B:Over\"] .az-browse-overridden").GetAttribute("title"));
        Assert.Contains("c:case", cut.Find("[data-path=\"C:Case\"] .az-browse-casewarn").GetAttribute("title"));
        Assert.NotEmpty(cut.FindAll("[data-path=\"D:Prob\"] .az-browse-problem"));
        Assert.Contains("2 files", cut.Find("[data-path=\"E:Dup\"] .az-browse-duplicate").GetAttribute("title"));
        Assert.Empty(cut.FindAll("[data-path=\"F:None\"] .az-browse-overridden, [data-path=\"F:None\"] .az-browse-casewarn, [data-path=\"F:None\"] .az-browse-problem, [data-path=\"F:None\"] .az-browse-unmanaged"));
        Assert.DoesNotContain(Sentinel, cut.Markup);
    }

    [Fact]
    public void Inspector_Copies_ListsEveryFileWithLineAndMaskedValues()
    {
        var cut = RenderBrowse(Seed([Plain("E:Dup", "1", "1") with { Copies = Copies("E:Dup", secretInSecrets: true) }]));
        ClickRow(cut, "E:Dup");

        var copies = cut.FindAll(".az-bi-copy");
        Assert.Equal(2, copies.Count);
        Assert.Contains("appsettings.local.json", copies[0].TextContent);
        Assert.Contains("line 7", copies[0].TextContent);
        Assert.Contains("plain-1", copies[0].TextContent);
        Assert.Contains("user-secrets", copies[1].TextContent);
        Assert.Contains(AzCfg.Ui.Application.Security.SecretPolicy.Mask, copies[1].TextContent);
        Assert.DoesNotContain(Sentinel, cut.Markup);
    }

    [Fact]
    public async Task Inspector_KeepThisCopy_ResolvesWithEqualSourceAndDestinationAndInvalidates()
    {
        var session = Seed([Plain("E:Dup", "1", "1") with { Copies = Copies("E:Dup") }]);
        var cut = RenderBrowse(session);
        ClickRow(cut, "E:Dup");
        var loads = Config.Loads.Count;

        cut.FindAll(".az-bi-copy")[0].QuerySelectorAll("fluent-button").First(b => b.TextContent.Trim() == "Keep this copy").Click();

        await cut.WaitForStateAsync(() => Duplicates.Resolved.Count == 1);
        Assert.Equal(new DuplicateResolution("E:Dup", Local, Local), Duplicates.Resolved[0]);
        cut.WaitForAssertion(() => Assert.True(Config.Loads.Count > loads));
    }

    [Fact]
    public async Task Inspector_MoveTo_ResolvesWithOtherFileAsDestination()
    {
        var session = Seed([Plain("E:Dup", "1", "1") with { Copies = Copies("E:Dup") }]);
        var cut = RenderBrowse(session);
        ClickRow(cut, "E:Dup");

        cut.FindAll(".az-bi-copy")[0].QuerySelectorAll("fluent-button").First(b => b.TextContent.Trim() == "Move to ‹user-secrets›").Click();

        await cut.WaitForStateAsync(() => Duplicates.Resolved.Count == 1);
        Assert.Equal(new DuplicateResolution("E:Dup", Local, Target), Duplicates.Resolved[0]);
    }

    [Fact]
    public void Inspector_ResolveFails_ToastsAndKeepsTheView()
    {
        Duplicates.Failure = new InvalidOperationException("E:Dup is a secret and cannot be written to a tracked file.");
        var cut = RenderBrowse(Seed([Plain("E:Dup", "1", "1") with { Copies = new LocalCopies("E:Dup", [new LocalCopy(Tracked, new LocalValue("E:Dup", "a"), false), new LocalCopy(Local, new LocalValue("E:Dup", "b"), false)]) }]));
        ClickRow(cut, "E:Dup");

        cut.FindAll(".az-bi-copy")[0].QuerySelectorAll("fluent-button").First(b => b.TextContent.Trim() == "Keep this copy").Click();

        Providers.WaitForAssertion(() => Assert.Contains("Resolve duplicate E:Dup failed", Providers.Markup));
        Assert.Empty(Duplicates.Resolved);
    }

    [Fact]
    public void Inspector_OpenInIde_OpensTheProjectFileAndDisablesUserSecrets()
    {
        var cut = RenderBrowse(Seed([Plain("E:Dup", "1", "1") with { Copies = Copies("E:Dup") }]));
        ClickRow(cut, "E:Dup");
        var copies = cut.FindAll(".az-bi-copy");

        copies[0].QuerySelectorAll("fluent-button").First(b => b.TextContent.Trim() == "Open in IDE").Click();

        Assert.Single(Opener.Opened);
        Assert.EndsWith("appsettings.local.json", Opener.Opened[0], StringComparison.Ordinal);
        Assert.True(copies[1].QuerySelectorAll("fluent-button").First(b => b.TextContent.Trim() == "Open in IDE").HasAttribute("disabled"));
    }

    [Fact]
    public void Inspector_OverriddenUnmanagedCaseAndProblem_ExplainThemselves()
    {
        var cut = RenderBrowse(Seed([Plain("B:Over", "1", "1") with { OverriddenBy = "appsettings.Production.json", IsUnmanaged = true, CaseMismatch = "b:over", HasProblem = true }]));
        ClickRow(cut, "B:Over");

        var text = cut.Markup;
        Assert.Contains("Overridden at runtime by", text);
        Assert.Contains("appsettings.Production.json", text);
        Assert.Contains("Not managed by azcfg", text);
        Assert.Contains("Differs only in case from", text);
        Assert.Contains("health problem names this key", text);
    }

    [Fact]
    public void Inspector_PlainKeyWithoutExtras_HasNoFilesSection()
    {
        var cut = RenderBrowse(Seed([Plain("F:None", "1", "1")]));
        ClickRow(cut, "F:None");

        Assert.DoesNotContain(cut.FindAll("h3, .az-section-title, summary"), e => e.TextContent.Trim() == "Files");
        Assert.Empty(cut.FindAll(".az-bi-copy"));
    }

    [Theory]
    [InlineData("Keep local", ConflictChoice.KeepLocal)]
    [InlineData("Keep remote", ConflictChoice.KeepRemote)]
    public async Task Inspector_Conflict_KeepLocalOrRemoteResolvesAndReloads(string label, ConflictChoice expected)
    {
        var cut = RenderBrowse(Seed([Plain("Db:Host", "h1", "h2", DiffKind.Conflict)]));
        ClickRow(cut, "Db:Host");
        var loads = Config.Loads.Count;

        Button(cut, label).Click();

        await cut.WaitForStateAsync(() => Workflow.Resolved.Count == 1);
        Assert.Equal(("Db:Host", expected), Workflow.Resolved[0]);
        cut.WaitForAssertion(() => Assert.True(Config.Loads.Count > loads));
    }

    [Fact]
    public async Task Inspector_Conflict_OwnValueSetsLocalThenKeepsLocal()
    {
        var cut = RenderBrowse(Seed([Plain("Db:Host", "h1", "h2", DiffKind.Conflict)]));
        ClickRow(cut, "Db:Host");

        Button(cut, "Own value").Click();
        cut.Find("input[aria-label=\"Own value\"]").Input("mine");
        Button(cut, "Save").Click();

        await cut.WaitForStateAsync(() => Workflow.Resolved.Count == 1);
        Assert.Equal(["SetPlain Db:Host=mine"], LocalValues.Calls);
        Assert.Equal(("Db:Host", ConflictChoice.KeepLocal), Workflow.Resolved[0]);
    }

    [Fact]
    public async Task Inspector_ConflictOfSecret_OwnValueUsesPasswordInputAndSecretWrite()
    {
        var cut = RenderBrowse(Seed([Secret("Api:Key") with { Status = DiffKind.Conflict }]));
        ClickRow(cut, "Api:Key");

        Button(cut, "Own value").Click();
        var input = cut.Find("input[aria-label=\"Own value\"]");
        Assert.Equal("password", input.GetAttribute("type"));
        input.Input(Sentinel);
        Button(cut, "Save").Click();

        await cut.WaitForStateAsync(() => Workflow.Resolved.Count == 1);
        Assert.Equal(["SetSecret Api:Key"], LocalValues.Calls);
        Assert.DoesNotContain(Sentinel, cut.Markup);
    }

    [Fact]
    public void Inspector_NoConflict_HasNoSyncActions()
    {
        var cut = RenderBrowse(Seed([Plain("Db:Host", "h1", "h1")]));
        ClickRow(cut, "Db:Host");

        Assert.False(HasButton(cut, "Own value"));
        Assert.False(HasButton(cut, "Keep remote"));
    }
}
