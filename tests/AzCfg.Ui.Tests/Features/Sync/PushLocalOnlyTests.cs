using Bunit;
using static AzCfg.Ui.Tests.Features.Sync.SyncFixtures;

namespace AzCfg.Ui.Tests.Features.Sync;

/// <summary>ADR 0017 D3: local-only keys of a tracked appsettings file are listed "not pushed" and pushed only when checked.</summary>
public sealed class PushLocalOnlyTests : SyncContext
{
    private static readonly string[] LocalOnly = ["AllowedHosts", "Logging:LogLevel:Default"];

    private void SeedPlans() =>
        Workflow.LocalOnlyPlan = (binding, env, included) => Plan(binding, env, [Add("A", "1"), .. included.Select(k => Add(k, "x"))])
            with
        { LocalOnly = [.. LocalOnly.Except(included)] };

    [Fact]
    public void LocalOnlyKeys_AreListedNotPushed_Unchecked()
    {
        SeedPlans();
        var cut = RenderSync(Seed(Binding()));

        Assert.Contains("Local only, not pushed (2)", cut.Markup);
        Assert.Equal(LocalOnly, cut.FindAll("[data-local-only]").Select(li => li.GetAttribute("data-local-only")));
        Assert.All(cut.FindAll("input.az-sync-localonly-check"), i => Assert.False(i.HasAttribute("checked")));
        Assert.Contains("1 of 1 changes", cut.Markup);
        Assert.Empty(Workflow.IncludedLocalOnly.Single());
    }

    [Fact]
    public void Checking_AKey_PlansItAgain_WithIncludeLocalOnly()
    {
        SeedPlans();
        var cut = RenderSync(Seed(Binding()));

        cut.Find("input[aria-label='Push AllowedHosts']").Change(true);

        cut.WaitForAssertion(() => Assert.Equal(["AllowedHosts"], Workflow.IncludedLocalOnly[^1]));
        cut.WaitForAssertion(() => Assert.Contains("2 of 2 changes", cut.Markup));
        Assert.Contains("Local only, not pushed (1)", cut.Markup);
        Assert.True(cut.Find("input[aria-label='Push AllowedHosts']").HasAttribute("checked"));

        cut.Find("input[aria-label='Push AllowedHosts']").Change(false);

        cut.WaitForAssertion(() => Assert.Empty(Workflow.IncludedLocalOnly[^1]));
        cut.WaitForAssertion(() => Assert.Contains("1 of 1 changes", cut.Markup));
    }

    [Fact]
    public void NoLocalOnlyKeys_NoSection()
    {
        var cut = RenderSync(Seed(Binding()));

        Assert.DoesNotContain("Local only", cut.Markup);
    }
}
