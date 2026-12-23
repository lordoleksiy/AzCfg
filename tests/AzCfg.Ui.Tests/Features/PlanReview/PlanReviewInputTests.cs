using System.Text.Json;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Plans;
using AzCfg.Ui.Application.PlanReview;
using AzCfg.Ui.Features.PlanReview;
using Bunit;
using static AzCfg.Ui.Tests.Application.PlanReview.PlanFixtures;

namespace AzCfg.Ui.Tests.Features.PlanReview;

public sealed class PlanReviewInputTests : PlanReviewContext
{
    private static readonly ScopedKey Secret = new(ConfigScope.Service, "Api:Key");

    /// <summary>The secret row needs input until the check is given one; then it is ready.</summary>
    private void SecretNeedsInput(bool canKeepPlain = false) =>
        Plans.OnCheck = (_, inputs) => Check(Row("A", PlanStatus.Ready), SecretCheckRow("Api:Key", inputs?.ContainsKey(Secret) == true ? PlanStatus.Ready : PlanStatus.RequiresInput, canKeepPlain));

    private static AngleSharp.Dom.IElement Field(IRenderedComponent<PlanReviewTab> cut, string key = "Api:Key") => cut.Find($"input[aria-label='Value of {key}']");

    [Fact]
    public async Task SensitiveRow_HasAPasswordFieldThatSaysWhichSecretInWhichVaultItWrites()
    {
        SecretNeedsInput();

        var cut = await OpenFileAsync();

        Assert.Equal("password", Field(cut).GetAttribute("type"));
        Assert.Contains("Creates or updates the secret orders--Api-Key in kv-stage.vault.azure.net", RowOf(cut, "Api:Key").QuerySelector("tr.az-plan-detail")!.TextContent);
        Assert.True(ButtonOf(cut, "Use value").HasAttribute("disabled"));
        Assert.DoesNotContain(cut.FindAll("fluent-button"), b => b.TextContent.Contains("Keep as plain value"));
        Assert.Contains(cut.FindAll("fluent-button"), b => b.TextContent.Contains("Link an existing secret"));
    }

    [Fact]
    public async Task PlainRowThatNeedsAValue_HasATextField()
    {
        Plans.OnCheck = (_, _) => Check(Row("Db:Host", PlanStatus.RequiresInput, value: null) with { Message = "A value is needed." });

        var cut = await OpenFileAsync();

        Assert.Equal("text", Field(cut, "Db:Host").GetAttribute("type"));
        Assert.DoesNotContain("secret", RowOf(cut, "Db:Host").QuerySelector("tr.az-plan-detail")!.TextContent);
    }

    [Fact]
    public async Task TypingAValue_ChecksAgainWithItInMemory_AndNeverRendersItBack()
    {
        SecretNeedsInput();
        var cut = await OpenFileAsync();

        Field(cut).Input(Sentinel);
        Assert.False(ButtonOf(cut, "Use value").HasAttribute("disabled"));
        Assert.DoesNotContain(Sentinel, cut.Markup);
        ButtonOf(cut, "Use value").Click();

        cut.WaitForAssertion(() => Assert.Contains("A value was given (hidden)", cut.Markup));
        var given = Assert.IsType<PlanInput.Value>(Plans.Checks[^1].Inputs[Secret]);
        Assert.Equal(Sentinel, given.Text.Reveal());
        Assert.False(given.KeepPlain);
        Assert.DoesNotContain(Sentinel, cut.Markup);
        Assert.DoesNotContain(Sentinel, Providers.Markup);
        Assert.Empty(cut.FindAll("input[type=password]"));
        Assert.False(BoxOf(cut, "Api:Key").HasAttribute("disabled"));
        Assert.True(BoxOf(cut, "Api:Key").HasAttribute("checked"));
        Assert.Contains("Review and apply (2)", cut.Markup);
    }

    [Fact]
    public async Task ATypedSecret_IsNotInTheMarkupStateLogsOrSerializedStateOfTheTab()
    {
        SecretNeedsInput();
        var cut = await OpenFileAsync();
        Field(cut).Input(Sentinel);
        ButtonOf(cut, "Use value").Click();
        cut.WaitForAssertion(() => Assert.Contains("A value was given (hidden)", cut.Markup));

        Assert.DoesNotContain(Sentinel, cut.Markup);
        Assert.DoesNotContain(Sentinel, Providers.Markup);
        Assert.DoesNotContain(Sentinel, JsonSerializer.Serialize(State.Inputs.Values.ToArray<object>()));
        Assert.DoesNotContain(Sentinel, State.Inputs.Values.Single().ToString());
        Assert.DoesNotContain(Sentinel, JsonSerializer.Serialize(State.Check));
        Assert.DoesNotContain(Runner.Runs, run => run.Title.Contains(Sentinel, StringComparison.Ordinal));
        Assert.DoesNotContain(Sentinel, State.ApplyMessage ?? string.Empty);
        Assert.DoesNotContain(Sentinel, State.CheckError ?? string.Empty);
    }

    [Fact]
    public async Task RemovingTheInput_ChecksAgainWithoutIt_AndTheFieldIsBack()
    {
        SecretNeedsInput();
        var cut = await OpenFileAsync();
        Field(cut).Input(Sentinel);
        ButtonOf(cut, "Use value").Click();
        cut.WaitForAssertion(() => Assert.Contains("A value was given (hidden)", cut.Markup));

        cut.Find("fluent-button[aria-label='Remove the input of Api:Key']").Click();

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("input[type=password]")));
        Assert.Empty(Plans.Checks[^1].Inputs);
        Assert.Empty(State.Inputs);
    }

    [Fact]
    public async Task KeepAsPlainValue_IsOfferedOnlyWhenTheRowCanKeepIt_AndSendsKeepPlain()
    {
        SecretNeedsInput(canKeepPlain: true);
        var cut = await OpenFileAsync();

        Field(cut).Input("PT30M");
        ButtonOf(cut, "Keep as plain value").Click();

        cut.WaitForAssertion(() => Assert.Contains("kept as a plain setting", cut.Markup));
        Assert.True(Assert.IsType<PlanInput.Value>(Plans.Checks[^1].Inputs[Secret]).KeepPlain);
    }

    [Fact]
    public async Task LinkAnExistingSecret_SendsALinkInput()
    {
        SecretNeedsInput();
        SecretNames.Names.Add(new SecretNameInfo("existing-secret", true));
        var cut = await OpenFileAsync();

        ButtonOf(cut, "Link an existing secret").Click();
        cut.WaitForAssertion(() => cut.Find("input[aria-label='Secret name']").Input("existing-secret"));
        cut.WaitForAssertion(() => ButtonOf(cut, "Link secret").Click());

        cut.WaitForAssertion(() => Assert.Contains("Linked to the existing secret existing-secret", cut.Markup));
        Assert.Equal(new PlanInput.Link("existing-secret"), Plans.Checks[^1].Inputs[Secret]);
    }

    [Fact]
    public async Task ARowThatRefusesTheInput_ShowsTheMessage_AndTheFieldStays()
    {
        Plans.OnCheck = (_, inputs) => inputs?.Count > 0 ? throw new ArgumentException("Row 'Api:Key' takes no such input.") : Check(SecretCheckRow("Api:Key"));
        var cut = await OpenFileAsync();

        Field(cut).Input("whatever");
        ButtonOf(cut, "Use value").Click();

        cut.WaitForAssertion(() => Assert.Contains("ArgumentException", cut.Markup));
        Assert.Empty(State.Inputs);
        Assert.Single(cut.FindAll("input[type=password]"));
    }

    [Fact]
    public async Task ClosingTheTab_ClearsTheTypedValues()
    {
        SecretNeedsInput();
        var cut = await OpenFileAsync();
        Field(cut).Input(Sentinel);
        ButtonOf(cut, "Use value").Click();
        cut.WaitForAssertion(() => Assert.Contains("A value was given (hidden)", cut.Markup));
        var state = State;

        Tabs.ForceClose(Tabs.Tabs.Single().Id);

        Assert.Empty(state.Inputs);
        Assert.Null(Reviews.Find(state.Id));
    }
}
