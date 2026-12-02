using AzCfg.Core.Model;
using AzCfg.Ui.Application.Workspace;

namespace AzCfg.Ui.Tests.Application.Workspace;

/// <summary>ADR 0017 D1: a tracked appsettings*.json is never safe for secrets, not even in "Keep config in project files" mode.</summary>
public sealed class AppSettingsSecretsSafetyTests : IDisposable
{
    private readonly WorkspaceProject _web;
    private readonly WorkspaceTestWorld _w;

    public AppSettingsSecretsSafetyTests()
    {
        var root = WorkspaceTestWorld.NewRoot();
        _web = WorkspaceTestWorld.ProjectAt(root, "src/Web", "Web");
        _w = new WorkspaceTestWorld([], [_web], root);
        var folder = Path.GetDirectoryName(_web.Project.CsprojPath)!;
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "appsettings.json"), "{}");
        _w.World.State.SaveProfileAsync(new UserProfile([_w.Env("dev")], GitIgnoreLocalFiles: true), default).GetAwaiter().GetResult();
    }

    public void Dispose() => _w.Dispose();

    [Fact]
    public async Task ProposeSetupAsync_GitIgnoreMode_MarksLocalFilesSafe_ButNeverAppSettings()
    {
        var binding = new ProjectBinding(_w.Root, "web", _w.Target(_web), _w.Target(_web), new Dictionary<string, Uri>());

        var proposal = await _w.Get<IWorkspaceService>().ProposeSetupAsync(new ProjectNode(_web, binding), default);

        var appSettings = Assert.Single(proposal.Resolution.TargetOptions, o => o.Target.Kind == LocalTargetKind.AppSettings);
        Assert.False(appSettings.IsSafeForSecrets);
        Assert.All(proposal.Resolution.TargetOptions.Where(o => o.Target.Kind != LocalTargetKind.AppSettings), o => Assert.True(o.IsSafeForSecrets));
    }
}
