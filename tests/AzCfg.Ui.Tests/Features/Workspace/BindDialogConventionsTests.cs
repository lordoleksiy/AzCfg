using AzCfg.Core.Model;
using AzCfg.Core.UseCases;
using AzCfg.Ui.Application.Workspace;
using AzCfg.Ui.Shared;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using static AzCfg.Ui.Tests.Features.Workspace.ShellFixtures;

namespace AzCfg.Ui.Tests.Features.Workspace;

/// <summary>S2c (ADR 0017 D1, D7): the bind wizard offers appsettings.json for values only and preselects the conventions.</summary>
public sealed class BindDialogConventionsTests : ShellContext
{
    private IBindingFlow Flow => Services.GetRequiredService<IBindingFlow>();

    private static LocalTargetOption Option(string project, LocalTargetKind kind, bool safe, bool exists = true) =>
        new(Target(project, kind), exists, safe);

    private void Seed(string name, ProjectKind kind, IReadOnlyList<LocalTargetOption> options, bool appSettings = true)
    {
        var files = appSettings ? new[] { File(name, ConfigFileKind.AppSettings) } : [];
        var info = new ProjectInfo($"{Root}/{name}", IdOf(name), name, kind == ProjectKind.Functions, null) { Kind = kind };
        var node = new ProjectNode(new WorkspaceProject(info, files), null);
        SeedTree(Tree([Solution("Shop", node)]));
        SeedEnvironments();
        WorkspaceService.Proposal = new ProjectSetupProposal(info, new ProjectResolution([name.ToLowerInvariant()], true, options, null));
    }

    private Task<bool> Start(string name)
    {
        _ = Providers;
        var task = Flow.BindAsync(IdOf(name));
        Providers.WaitForAssertion(() => Assert.Contains("az-bind", Providers.Markup));
        return task;
    }

    private List<string> Labels(string group) =>
        [.. Providers.FindAll($"input[name='{group}']").Select(i => i.ParentElement!.QuerySelector("span")!.TextContent.Trim())];

    private List<string> Checked(string group) =>
        [.. Providers.FindAll($"input[name='{group}']").Where(i => i.HasAttribute("checked")).Select(i => i.ParentElement!.QuerySelector("span")!.TextContent.Trim())];

    [Fact]
    public async Task WebProject_AppSettingsJson_IsOfferedForValuesButNeverForSecrets()
    {
        Seed("Web", ProjectKind.Web, [Option("Web", LocalTargetKind.AppSettingsLocal, true), Option("Web", LocalTargetKind.UserSecrets, true)]);
        var task = Start("Web");

        Assert.Contains("appsettings.json", Labels("az-bind-values"));
        Assert.DoesNotContain(Labels("az-bind-secrets"), l => l.StartsWith("appsettings.json", StringComparison.Ordinal));
        Assert.Contains("only App Configuration values are written", Providers.Markup);
        Click(Providers, "Cancel");
        Assert.False(await task);
    }

    [Fact]
    public async Task AppSettingsOptionFromCore_EvenIfReportedSafe_IsNotInTheSecretsList()
    {
        var appSettings = new LocalTargetOption(new LocalTargetBinding(LocalTargetKind.AppSettings, IdOf("Web"), LocalFileFormat.NestedJson), true, true);
        Seed("Web", ProjectKind.Web, [appSettings, Option("Web", LocalTargetKind.UserSecrets, true)]);
        var task = Start("Web");

        Assert.Equal(["user-secrets"], Labels("az-bind-secrets"));
        Assert.Single(Labels("az-bind-values"), l => l == "appsettings.json");
        Click(Providers, "Cancel");
        await task;
    }

    [Fact]
    public async Task WebProject_RecommendedTargetsArePreselectedWithTheReason()
    {
        Seed("Web", ProjectKind.Web, [Option("Web", LocalTargetKind.UserSecrets, true), Option("Web", LocalTargetKind.AppSettingsLocal, true)]);
        var task = Start("Web");

        Assert.Equal(["appsettings.local.json"], Checked("az-bind-values"));
        Assert.Equal(["user-secrets"], Checked("az-bind-secrets"));
        var note = Providers.Find(".az-bind-recommend").TextContent;
        Assert.Contains("appsettings.local.json", note);
        Assert.Contains("user-secrets", note);
        Assert.Contains("Values in git-ignored appsettings.local.json", note);
        Click(Providers, "Bind");
        Providers.WaitForAssertion(() => Assert.Contains("Pull dev now?", Providers.Markup));
        Click(Providers, "Not now");
        Assert.True(await task);
        var (_, values, secrets) = Assert.Single(WorkspaceService.Binds);
        Assert.Equal(LocalTargetKind.AppSettingsLocal, values.Kind);
        Assert.Equal(LocalTargetKind.UserSecrets, secrets.Kind);
    }

    [Fact]
    public async Task FunctionsProject_LocalSettingsIsRecommendedForBoth_AndAppSettingsJsonIsNotOffered()
    {
        Seed("Fn", ProjectKind.Functions, [Option("Fn", LocalTargetKind.UserSecrets, true), Option("Fn", LocalTargetKind.LocalSettings, true)], appSettings: false);
        var task = Start("Fn");

        Assert.Equal(["local.settings.json"], Checked("az-bind-values"));
        Assert.Equal(["local.settings.json"], Checked("az-bind-secrets"));
        Assert.DoesNotContain("appsettings.json", Labels("az-bind-values"));
        Assert.Contains("Azure Functions read local settings only from local.settings.json.", Providers.Find(".az-bind-recommend").TextContent);
        Click(Providers, "Cancel");
        await task;
    }

    [Fact]
    public async Task AppSettingsJson_Missing_IsMarkedAsNewFile_AndCanBeChosenForValues()
    {
        Seed("Web", ProjectKind.Web, [Option("Web", LocalTargetKind.UserSecrets, true)], appSettings: false);
        var task = Start("Web");

        Assert.Contains("appsettings.json (new file)", Labels("az-bind-values"));
        var input = Providers.FindAll("input[name='az-bind-values']").Single(i => i.ParentElement!.TextContent.Contains("appsettings.json", StringComparison.Ordinal));
        input.Change(true);
        Click(Providers, "Bind");
        Providers.WaitForAssertion(() => Assert.Contains("Pull dev now?", Providers.Markup));
        Click(Providers, "Not now");
        Assert.True(await task);
        var (_, values, secrets) = Assert.Single(WorkspaceService.Binds);
        Assert.Equal(LocalTargetKind.AppSettings, values.Kind);
        Assert.Equal("appsettings.json", values.ResolvedFileName);
        Assert.Equal(LocalTargetKind.UserSecrets, secrets.Kind);
    }
}
