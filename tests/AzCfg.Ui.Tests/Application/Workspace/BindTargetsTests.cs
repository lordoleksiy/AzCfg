using AzCfg.Core.Model;
using AzCfg.Core.UseCases;
using AzCfg.Ui.Application.Workspace;

namespace AzCfg.Ui.Tests.Application.Workspace;

public sealed class BindTargetsTests
{
    private const string Csproj = "C:/src/App/App.csproj";

    private static LocalTargetBinding Target(LocalTargetKind kind, string? file = null) =>
        new(kind, Csproj, kind == LocalTargetKind.LocalSettings ? LocalFileFormat.FlatDictionary : LocalFileFormat.NestedJson, file);

    private static ProjectSetupProposal Proposal(ProjectKind kind, ProjectBinding? existing = null, params LocalTargetOption[] options) =>
        new(new ProjectInfo("C:/src/App", Csproj, "App", kind == ProjectKind.Functions, null, kind == ProjectKind.Library) { Kind = kind },
            new ProjectResolution(["app"], true, options, existing));

    [Fact]
    public void From_WebProject_AddsAppSettingsJsonForValuesOnly()
    {
        var choices = BindTargets.From(Proposal(ProjectKind.Web, null, new LocalTargetOption(Target(LocalTargetKind.UserSecrets), true, true)), appSettingsExists: true);

        var appSettings = Assert.Single(choices.Values, o => o.Target.Kind == LocalTargetKind.AppSettings);
        Assert.True(appSettings.Exists);
        Assert.False(appSettings.IsSafeForSecrets);
        Assert.Equal("appsettings.json", appSettings.Target.ResolvedFileName);
        Assert.DoesNotContain(choices.Secrets, o => o.Target.Kind == LocalTargetKind.AppSettings);
    }

    [Fact]
    public void From_AppSettingsOptionReportedSafe_IsStillNeverASecretsOption()
    {
        var choices = BindTargets.From(Proposal(ProjectKind.Web, null, new LocalTargetOption(Target(LocalTargetKind.AppSettings), true, true), new LocalTargetOption(Target(LocalTargetKind.AppSettings), true, true)), false);

        Assert.Single(choices.Values);
        Assert.Empty(choices.Secrets);
    }

    [Theory]
    [InlineData(ProjectKind.Functions)]
    [InlineData(ProjectKind.Library)]
    public void From_FunctionsOrLibrary_DoesNotOfferAppSettingsJson(ProjectKind kind) =>
        Assert.DoesNotContain(BindTargets.From(Proposal(kind), true).Values, o => o.Target.Kind == LocalTargetKind.AppSettings);

    [Fact]
    public void From_Rebind_KeepsTheCurrentValuesFileListed()
    {
        var current = Target(LocalTargetKind.AppSettings, "appsettings.Development.json");
        var existing = new ProjectBinding("C:/src/App", "app", current, Target(LocalTargetKind.UserSecrets), new Dictionary<string, Uri>());

        var choices = BindTargets.From(Proposal(ProjectKind.Web, existing), true);

        Assert.Contains(choices.Values, o => o.Target == current);
        Assert.Equal((current, existing.SecretsTarget), BindTargets.Preselect(choices, existing));
    }

    [Fact]
    public void Preselect_Functions_RecommendsLocalSettingsForBoth()
    {
        var choices = BindTargets.From(
            Proposal(ProjectKind.Functions, null, new LocalTargetOption(Target(LocalTargetKind.UserSecrets), true, true), new LocalTargetOption(Target(LocalTargetKind.LocalSettings), true, true)), false);

        var (values, secrets) = BindTargets.Preselect(choices, null);

        Assert.Equal(LocalTargetKind.LocalSettings, values!.Kind);
        Assert.Equal(LocalTargetKind.LocalSettings, secrets!.Kind);
        Assert.Contains("local.settings.json", choices.Recommendation!.Reason);
    }

    [Fact]
    public void Preselect_RecommendedSecretsTargetUnsafe_FallsBackToTheFirstSafeOne()
    {
        var choices = BindTargets.From(
            Proposal(ProjectKind.Functions, null, new LocalTargetOption(Target(LocalTargetKind.LocalSettings), true, false), new LocalTargetOption(Target(LocalTargetKind.UserSecrets), true, true)), false);

        var (values, secrets) = BindTargets.Preselect(choices, null);

        Assert.Equal(LocalTargetKind.LocalSettings, values!.Kind);
        Assert.Equal(LocalTargetKind.UserSecrets, secrets!.Kind);
    }

    [Fact]
    public void Preselect_Library_NoRecommendation_TakesTheFirstOptions()
    {
        var choices = BindTargets.From(Proposal(ProjectKind.Library, null, new LocalTargetOption(Target(LocalTargetKind.UserSecrets), true, true)), false);

        Assert.Null(choices.Recommendation);
        Assert.Equal(LocalTargetKind.UserSecrets, BindTargets.Preselect(choices, null).Values!.Kind);
    }
}
