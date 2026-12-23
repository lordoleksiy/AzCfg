using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Environments;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Features.Compare;
using AzCfg.Ui.Features.Platform;
using AzCfg.Ui.Shared;
using AzCfg.Ui.Tests.Features.Browse;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using static AzCfg.Ui.Tests.Features.Browse.BrowseFixtures;

namespace AzCfg.Ui.Tests.Features.Compare;

public sealed class PromoteCommandTests : BrowseContext
{
    private static readonly ConfigEnvironment Stage = new("stage", new Uri("https://stage.azconfig.io"), null, false);

    protected override void ConfigureServices(IServiceCollection services) => services.AddCompareFeature();

    private ICommandRegistry Commands => Services.GetRequiredService<ICommandRegistry>();

    private bool Enabled => Commands.All.First(c => c.Id == CommandIds.Promote).IsEnabled?.Invoke() != false;

    private ProjectSession Open(ProjectMode mode = ProjectMode.Browse, string env = "dev")
    {
        var session = Seed([Plain("Db:Host", "h1", "h1")], "dev", env, mode);
        Workspace.SetEnvironments(new EnvironmentsSnapshot(null, [Dev, Stage, Prod]));
        Tabs.Open(new TabDescriptor(TabKind.Project, ProjectId), "Orders");
        return session;
    }

    private void ClickDialog(string text) =>
        Providers.WaitForAssertion(() => Providers.FindAll("fluent-button").First(b => b.TextContent.Trim() == text).Click());

    private string Selected(string label) => Providers.Find($"select[aria-label='{label}'] option[selected]").TextContent.Trim();

    private static (CompareSide?, CompareSide?, ProjectMode) State(ProjectSession s) => (s.CompareLeft, s.CompareRight, s.Mode);

    [Theory]
    [InlineData("promote")]
    [InlineData("transfer")]
    public void Palette_FindsItFirstByBothWords(string query)
    {
        Open();
        var items = Services.GetRequiredService<PaletteSearch>().Search(query, PaletteMode.Commands);
        Assert.Contains("Promote / Transfer", items[0].Label);
        Assert.True(items[0].Enabled);
    }

    [Fact]
    public async Task Run_SidesUnknown_AsksWithActiveAndNextProposed_ThenOpensCompareWithoutADraft()
    {
        var session = Open();
        var running = Commands.ExecuteAsync(CommandIds.Promote);
        Providers.WaitForAssertion(() => Assert.Equal(("dev", "stage"), (Selected("Source environment"), Selected("Target environment"))));
        Assert.Contains("Promote / Transfer keys", Providers.Markup);
        Providers.Find("select[aria-label='Target environment']").Change("prod");
        ClickDialog("Open Compare");
        await running;
        Assert.Equal((new CompareSide.Environment(Dev), new CompareSide.Environment(Prod), ProjectMode.Compare), State(session));
        Assert.Equal("dev", session.EnvironmentName);
        Assert.Equal(0, session.TotalPending);
        Assert.Empty(Drafts.Calls);
    }

    [Fact]
    public async Task Run_Cancelled_ChangesNothing()
    {
        var session = Open();
        var running = Commands.ExecuteAsync(CommandIds.Promote);
        ClickDialog("Cancel");
        await running;
        Assert.Equal((null, null, ProjectMode.Browse), State(session));
    }

    [Fact]
    public async Task Run_SameEnvironmentTwice_CannotBeOpened()
    {
        Open();
        var running = Commands.ExecuteAsync(CommandIds.Promote);
        Providers.WaitForAssertion(() => Assert.Equal("stage", Selected("Target environment")));
        Providers.Find("select[aria-label='Target environment']").Change("dev");
        Providers.WaitForAssertion(() => Assert.Contains("Choose two different environments.", Providers.Markup));
        Assert.True(Providers.FindAll("fluent-button").First(b => b.TextContent.Trim() == "Open Compare").HasAttribute("disabled"));
        ClickDialog("Cancel");
        await running;
    }

    [Fact]
    public async Task Run_SidesKnownFromCompare_OpensThemWithoutAsking()
    {
        var session = Open();
        session.SetComparison(new CompareSide.Environment(Stage), new CompareSide.Environment(Prod), null);
        Assert.True(await Commands.ExecuteAsync(CommandIds.Promote));
        Assert.Equal((new CompareSide.Environment(Stage), new CompareSide.Environment(Prod), ProjectMode.Compare), State(session));
    }

    [Fact]
    public async Task Run_InsideCompare_AsksWithTheCurrentPair()
    {
        var session = Open(ProjectMode.Compare);
        session.SetComparison(new CompareSide.Environment(Stage), new CompareSide.Environment(Prod), null);
        var running = Commands.ExecuteAsync(CommandIds.Promote);
        Providers.WaitForAssertion(() => Assert.Equal(("stage", "prod"), (Selected("Source environment"), Selected("Target environment"))));
        ClickDialog("Cancel");
        await running;
    }

    [Fact]
    public void Disabled_WithoutASecondEnvironment()
    {
        Open();
        Assert.True(Enabled);
        Workspace.SetEnvironments(new EnvironmentsSnapshot(null, [Dev]));
        Assert.False(Enabled);
    }

    [Fact]
    public async Task Run_WithoutABoundProject_SaysHowToOpenOne()
    {
        var session = Open();
        Tabs.Open(new TabDescriptor(TabKind.Welcome), "Welcome");
        Assert.True(await Commands.ExecuteAsync(CommandIds.Promote));
        Providers.WaitForAssertion(() => Assert.Contains("Open a project bound to a service first", Providers.Markup));
        Assert.Equal((null, null, ProjectMode.Browse), State(session));
    }

    [Theory]
    [InlineData("dev", "dev", "stage")]
    [InlineData("dev", "prod", "prod")]
    [InlineData("prod", "prod", "dev")]
    [InlineData(null, null, "stage")]
    public void TransferDefault_ActiveToSelected_ElseToTheNext(string? active, string? selected, string target)
    {
        var pair = CompareSides.TransferDefault(Binding(active), [Dev, Stage, Prod], selected);
        Assert.Equal((active ?? "dev", target), (pair?.Source.Name, pair?.Target.Name));
    }
}
