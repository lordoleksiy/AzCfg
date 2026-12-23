using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Environments;
using AzCfg.Ui.Application.Operations;
using AzCfg.Ui.Application.PlanReview;
using AzCfg.Ui.Application.State;
using AzCfg.Ui.Application.Workspace;
using AzCfg.Ui.Tests.Features.Sync.Fakes;
using static AzCfg.Ui.Tests.Application.PlanReview.PlanFixtures;

namespace AzCfg.Ui.Tests.Application.PlanReview;

public sealed class PlanReviewServiceTests
{
    private const string Path = "C:/plans/plan.json";

    private static readonly ScopedKey A = new(ConfigScope.Service, "A");
    private static readonly ScopedKey S = new(ConfigScope.Service, "Api:Key");

    private readonly FakePlanFileService _plans = new();
    private readonly FakeWorkspaceService _workspaceService = new();
    private readonly FakeOperationRunner _runner = new();
    private readonly WorkspaceState _workspace = new();
    private readonly TabsState _tabs = new();
    private readonly PlanReviews _reviews;
    private readonly StubLoader _loader;
    private readonly PlanReviewService _service;
    private PlanFileLoad _load = new(File(SetRow("A"), SecretRow("Api:Key")), Binding(), null);

    public PlanReviewServiceTests()
    {
        _reviews = new PlanReviews(_tabs);
        _loader = new StubLoader(() => _load);
        _workspace.SetEnvironments(new EnvironmentsSnapshot(null, [Dev, Stage]));
        _service = new PlanReviewService(_loader, _plans, _workspaceService, _reviews, _workspace, new WorkbenchNavigator(_tabs, new ProjectSessions(), _workspace), _runner);
    }

    private async Task<PlanReviewState> OpenAsync() => await _service.OpenAsync(Path, "C:/src", CancellationToken.None);

    [Fact]
    public async Task OpenFile_RegistersTheStateAndOpensTheTab_WithoutCallingAzure()
    {
        var state = await OpenAsync();

        Assert.Equal(new TabDescriptor(TabKind.PlanReview, PlanId: $"file:{Path}"), _tabs.Tabs.Single().Descriptor);
        Assert.Equal("Review plan", _tabs.Tabs.Single().Title);
        Assert.Equal("plan.json", state.FileName);
        Assert.Same(state, _reviews.Find($"file:{Path}"));
        Assert.Null(state.Check);
        Assert.Empty(_plans.Checks);
        Assert.Equal([(Path, "C:/src")], _loader.Loads);
    }

    [Fact]
    public async Task OpenFile_ABadFile_OpensATabThatSaysWhy()
    {
        _load = PlanFileLoad.Failed("This is not a usable plan file.");

        var state = await OpenAsync();

        Assert.Equal("This is not a usable plan file.", state.Error);
        Assert.Null(state.File);
        Assert.Single(_tabs.Tabs);
    }

    [Fact]
    public async Task OpenFile_TheSameFileAgain_ActivatesTheTabAndStartsOver()
    {
        var first = await OpenAsync();
        first.SetInput(S, new PlanInput.Value(new SecretString(Sentinel)));

        var second = await OpenAsync();

        Assert.Single(_tabs.Tabs);
        Assert.NotSame(first, second);
        Assert.Empty(first.Inputs);
    }

    [Fact]
    public async Task Check_UsesEnvironmentsAndInputs_AndSelectsTheReadyRows()
    {
        _plans.OnCheck = (_, _) => Check(Row("A", PlanStatus.Ready), Blocked("B", PlanReason.Stale, "changed"));
        var state = await OpenAsync();

        await _service.CheckAsync(state, CancellationToken.None);

        Assert.Equal([A], state.Selected);
        Assert.Single(_plans.Checks);
        Assert.Equal(("Check plan for stage", OperationKind.Read), _runner.Runs.Last());
    }

    [Fact]
    public async Task Check_ThatFails_ShowsTheMessageAndKeepsTheOldCheck()
    {
        var state = await OpenAsync();
        await _service.CheckAsync(state, CancellationToken.None);
        var before = state.Check;
        _plans.OnCheck = (_, _) => throw new PlanFileException("The environment 'stage' is not in your profile.");

        await _service.CheckAsync(state, CancellationToken.None);

        Assert.Equal(nameof(PlanFileException), state.CheckError);
        Assert.Same(before, state.Check);
    }

    [Fact]
    public async Task SetInput_ChecksAgainWithTheInput_AndTheRowJoinsTheSelectionWhenItTurnsReady()
    {
        _plans.OnCheck = (_, inputs) => Check(Row("A", PlanStatus.Ready), SecretCheckRow("Api:Key", inputs?.ContainsKey(S) == true ? PlanStatus.Ready : PlanStatus.RequiresInput));
        var state = await OpenAsync();
        await _service.CheckAsync(state, CancellationToken.None);
        Assert.Equal([A], state.Selected);

        await _service.SetInputAsync(state, S, new PlanInput.Value(new SecretString(Sentinel)), CancellationToken.None);

        Assert.Equal(new HashSet<ScopedKey> { A, S }, state.Selected);
        Assert.Equal(Sentinel, ((PlanInput.Value)_plans.Checks[^1].Inputs[S]).Text.Reveal());
    }

    [Fact]
    public async Task SetInput_TheCheckRefusesIt_DropsTheInput()
    {
        var state = await OpenAsync();
        await _service.CheckAsync(state, CancellationToken.None);
        _plans.OnCheck = (_, inputs) => inputs?.Count > 0 ? throw new ArgumentException("Row 'Api:Key' takes no input.") : Check();

        await _service.SetInputAsync(state, S, new PlanInput.Link("some-secret"), CancellationToken.None);

        Assert.Empty(state.Inputs);
        Assert.NotNull(state.CheckError);
    }

    [Fact]
    public async Task ClearInput_ChecksAgainWithoutIt()
    {
        var state = await OpenAsync();
        state.SetInput(S, new PlanInput.Link("x"));
        await _service.CheckAsync(state, CancellationToken.None);

        await _service.ClearInputAsync(state, S, CancellationToken.None);

        Assert.Empty(state.Inputs);
        Assert.Empty(_plans.Checks[^1].Inputs);
    }

    [Fact]
    public async Task PlanAgain_MakesTheRowExpectWhatTheCheckSaw_AndChecksAgain_WithoutWritingTheFile()
    {
        var staleRow = Blocked("A", PlanReason.Stale, "changed", exists: true) with { Now = new PlanExpected(true, "etag-now") };
        _plans.OnCheck = (file, _) => file.Changes[0].Expected.ETag == "etag-now" ? Check(Row("A", PlanStatus.Ready, exists: true)) : Check(staleRow);
        var state = await OpenAsync();
        await _service.CheckAsync(state, CancellationToken.None);
        Assert.Empty(state.Selected);

        await _service.PlanAgainAsync(state, A, CancellationToken.None);

        Assert.Equal("etag-now", state.File!.Changes[0].Expected.ETag);
        Assert.Equal([A], state.Selected);
        Assert.Equal(2, _plans.Checks.Count);
    }

    [Fact]
    public async Task SetVault_SavesTheVaultOfTheTargetEnvironment_ChecksAgain_AndUpdatesTheWorkspace()
    {
        _workspace.SetTree(new WorkspaceTree("C:/src", [], [Node(Binding())]));
        var state = await OpenAsync();
        await _service.CheckAsync(state, CancellationToken.None);

        await _service.SetVaultAsync(state, new Uri("https://kv-new.vault.azure.net"), CancellationToken.None);

        Assert.Equal([("stage", new Uri("https://kv-new.vault.azure.net"))], _workspaceService.Vaults);
        Assert.Equal(new Uri("https://kv-new.vault.azure.net"), state.Binding!.VaultByEnvironment["stage"]);
        Assert.Equal(new Uri("https://kv-new.vault.azure.net"), _workspace.FindProject(ProjectId)!.Binding!.VaultByEnvironment["stage"]);
        Assert.Equal(2, _plans.Checks.Count);
    }

    [Fact]
    public async Task Apply_Applied_ClearsInputs_KeepsTheOutcomePerRow_AndChecksAgainWithoutInputs()
    {
        _plans.OnCheck = (_, inputs) => Check(Row("A", PlanStatus.Ready), SecretCheckRow("Api:Key", inputs?.ContainsKey(S) == true ? PlanStatus.Ready : PlanStatus.Blocked));
        var state = await OpenAsync();
        await _service.SetInputAsync(state, S, new PlanInput.Value(new SecretString(Sentinel)), CancellationToken.None);
        var ids = new HashSet<ScopedKey> { A, S };

        var outcome = await _service.ApplyAsync(state, ids, new ApplyOptions("stage"), CancellationToken.None);

        Assert.Equal(PlanApplyKind.Applied, outcome.Kind);
        Assert.Equal(2, outcome.Applied);
        Assert.Equal(("Apply plan to stage", OperationKind.Write), _runner.Runs.Last(r => r.Kind == OperationKind.Write));
        Assert.Equal(Sentinel, ((PlanInput.Value)_plans.Applies.Single().Inputs[S]).Text.Reveal());
        Assert.Equal(new ApplyOptions("stage"), _plans.Applies.Single().Options);
        Assert.Empty(state.Inputs);
        Assert.Empty(_plans.Checks[^1].Inputs);
        Assert.All(state.Outcomes.Values, o => Assert.Equal(PlanRowOutcome.Applied, o));
        Assert.Equal("Applied 2 changes to stage.", state.ApplyMessage);
    }

    [Fact]
    public async Task Apply_AConflictOnOneRow_IsReportedPerRow()
    {
        _plans.OnApply = _ => new PlanApplyResult(Check(), new ApplyResult(1, ["orders:Api:Key"]));
        var state = await OpenAsync();

        var outcome = await _service.ApplyAsync(state, new HashSet<ScopedKey> { A, S }, new ApplyOptions(), CancellationToken.None);

        Assert.Equal(PlanApplyKind.Partial, outcome.Kind);
        Assert.Equal(PlanRowOutcome.Applied, state.Outcomes[A]);
        Assert.Equal(PlanRowOutcome.Conflict, state.Outcomes[S]);
        Assert.Contains("1 changed in Azure meanwhile (412)", state.ApplyMessage);
        Assert.Contains("Api:Key", state.ApplyMessage);
    }

    [Fact]
    public async Task Apply_Refused_WritesNothing_KeepsTheInputsAndShowsTheFreshCheck()
    {
        var fresh = Check(Blocked("A", PlanReason.Stale, "changed"));
        _plans.OnApply = _ => new PlanApplyResult(fresh, null);
        var state = await OpenAsync();
        state.SetInput(S, new PlanInput.Link("existing"));

        var outcome = await _service.ApplyAsync(state, new HashSet<ScopedKey> { A }, new ApplyOptions(), CancellationToken.None);

        Assert.Equal(PlanApplyKind.NothingWritten, outcome.Kind);
        Assert.Same(fresh, state.Check);
        Assert.Single(state.Inputs);
        Assert.Empty(state.Outcomes);
        Assert.Contains("Nothing was written", state.ApplyMessage);
    }

    [Fact]
    public async Task Apply_ThatThrows_IsFailed_AndKeepsTheInputs()
    {
        _plans.OnApply = _ => throw new InvalidOperationException("Confirm the environment.");
        var state = await OpenAsync();
        state.SetInput(S, new PlanInput.Link("existing"));

        var outcome = await _service.ApplyAsync(state, new HashSet<ScopedKey> { A }, new ApplyOptions(), CancellationToken.None);

        Assert.Equal(PlanApplyKind.Failed, outcome.Kind);
        Assert.Single(state.Inputs);
        Assert.NotNull(state.CheckError);
    }

    [Fact]
    public async Task OpenTransfer_MakesAnInMemoryPlanWithChangedKeysIncluded_AndOpensItsTab()
    {
        _plans.Transfer = File(SetRow("A"));

        var error = await _service.OpenTransferAsync(Binding(), new CompareSide.Environment(Dev), new CompareSide.Environment(Stage), CancellationToken.None);

        Assert.Null(error);
        Assert.Equal([(Dev, Stage, new PromoteOptions(IncludeChanged: true))], _plans.Transfers);
        var tab = Assert.Single(_tabs.Tabs);
        Assert.Equal("Transfer dev → stage", tab.Title);
        var state = _reviews.Find(tab.Descriptor.PlanId)!;
        Assert.Equal(PlanOrigin.Transfer, state.Origin);
        Assert.Null(state.FileName);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task OpenTransfer_ALocalSide_IsRefusedWithAReason_AndNothingIsRead(bool leftLocal, bool rightLocal)
    {
        CompareSide left = leftLocal ? new CompareSide.Local() : new CompareSide.Environment(Dev);
        CompareSide right = rightLocal ? new CompareSide.Local() : new CompareSide.Environment(Stage);

        var error = await _service.OpenTransferAsync(Binding(), left, right, CancellationToken.None);

        Assert.Equal("Needs two environments; Local is not one.", error);
        Assert.Empty(_plans.Transfers);
        Assert.Empty(_tabs.Tabs);
    }

    [Fact]
    public async Task OpenTransfer_ARemoteSide_IsRefusedWithAReason()
    {
        var remote = Stage with { Remote = new AzCfg.Core.Remotes.BoundRemote("func", AzCfg.Core.Remotes.RemoteResolver.ParseLocation("/subscriptions/s/resourceGroups/rg/providers/Microsoft.Web/sites/app")) };

        var error = await _service.OpenTransferAsync(Binding(), new CompareSide.Environment(Dev), new CompareSide.Environment(remote), CancellationToken.None);

        Assert.Contains("env@remote", error);
        Assert.Empty(_plans.Transfers);
    }

    [Fact]
    public async Task OpenTransfer_WhenAzureFails_ReportsTheMessage()
    {
        var failing = new FailingPlans();
        var service = new PlanReviewService(_loader, failing, _workspaceService, _reviews, _workspace, new WorkbenchNavigator(_tabs, new ProjectSessions(), _workspace), _runner);

        var error = await service.OpenTransferAsync(Binding(), new CompareSide.Environment(Dev), new CompareSide.Environment(Stage), CancellationToken.None);

        Assert.Equal(nameof(HttpRequestException), error);
        Assert.Empty(_tabs.Tabs);
    }

    private sealed class FailingPlans : IPlanFileService
    {
        public Task<PlanFile> CreateTransferAsync(ProjectBinding binding, ConfigEnvironment from, ConfigEnvironment to, PromoteOptions options, IReadOnlyList<string>? keys, CancellationToken ct) =>
            throw new HttpRequestException();

        public Task<PlanFile> CreateEditAsync(ProjectBinding binding, ConfigEnvironment env, IReadOnlyList<PlanEdit> edits, CancellationToken ct) => throw new NotSupportedException();

        public Task<PlanCheck> CheckAsync(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, PlanFile file, IReadOnlyDictionary<ScopedKey, PlanInput>? inputs, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<PlanApplyResult> ApplyAsync(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, PlanFile file, IReadOnlySet<ScopedKey>? selected, IReadOnlyDictionary<ScopedKey, PlanInput>? inputs, ApplyOptions options, CancellationToken ct) =>
            throw new NotSupportedException();
    }
}
