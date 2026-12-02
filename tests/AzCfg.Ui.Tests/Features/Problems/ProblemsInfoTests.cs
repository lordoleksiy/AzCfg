using AzCfg.Core.Health;
using AzCfg.Ui.Features.Problems;
using AzCfg.Ui.Tests.Features.Sync;
using Bunit;

namespace AzCfg.Ui.Tests.Features.Problems;

/// <summary>S2c (ADR 0017 D7): Info findings get their own group, conventions findings offer "Rebind…".</summary>
public sealed class ProblemsInfoTests : ProblemsContext
{
    [Fact]
    public void Render_InfoFindings_AreGroupedAsInfo_NotAsWarnings()
    {
        Problems.Rows.AddRange([
            Row(HealthSeverity.Warning, HealthCheckKind.LocalTargetNotLoaded, "appsettings.local.json is not loaded by the project."),
            Row(HealthSeverity.Info, HealthCheckKind.TargetNotConventional, "The binding differs from the recommended targets."),
        ]);

        var cut = Render<ProblemsSection>();

        cut.WaitForAssertion(() => Assert.Contains("1 info", cut.Markup));
        Assert.Contains("1 warnings", cut.Markup);
        Assert.Equal("Info (1)", cut.Find("[data-severity=info] .az-problems-group-title").TextContent.Trim());
        Assert.Equal("Warnings (1)", cut.Find("[data-severity=warning] .az-problems-group-title").TextContent.Trim());
        Assert.Contains("differs from the recommended", cut.Find("[data-severity=info] .az-problem").TextContent);
    }

    [Fact]
    public void Render_NoInfo_HidesTheInfoCount()
    {
        Problems.Rows.Add(Row(HealthSeverity.Warning, HealthCheckKind.LocalTargetNotLoaded, "x"));

        var cut = Render<ProblemsSection>();

        cut.WaitForAssertion(() => Assert.Contains("1 warnings", cut.Markup));
        Assert.DoesNotContain(" info", cut.Find(".az-problems-head").TextContent);
    }

    [Theory]
    [InlineData(HealthSeverity.Info, HealthCheckKind.TargetNotConventional)]
    [InlineData(HealthSeverity.Warning, HealthCheckKind.LocalTargetNotLoaded)]
    public void Click_Rebind_OpensTheBindWizardOfTheProject(HealthSeverity severity, HealthCheckKind kind)
    {
        Problems.Rows.Add(Row(severity, kind, "finding", fix: "azcfg config set project.values local-settings:."));
        var cut = Render<ProblemsSection>();
        cut.WaitForAssertion(() => Assert.Contains("Rebind…", cut.Markup));

        Click(cut, "Rebind…");

        cut.WaitForAssertion(() => Assert.Equal([SyncFixtures.ProjectId], BindingFlow.Calls));
        Assert.Contains("Copy fix", cut.Markup);
    }

    [Theory]
    [InlineData(HealthCheckKind.TargetNotConventional, ProblemAction.Rebind)]
    [InlineData(HealthCheckKind.LocalTargetNotLoaded, ProblemAction.Rebind)]
    [InlineData(HealthCheckKind.ValuesTargetNotIgnored, ProblemAction.OpenSettings)]
    public void PrimaryOf_NewKinds(HealthCheckKind kind, ProblemAction expected) =>
        Assert.Equal(expected, ProblemActions.PrimaryOf(Row(HealthSeverity.Info, kind, "m")));
}
