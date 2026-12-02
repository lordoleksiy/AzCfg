using AzCfg.Core.Model;
using AzCfg.Ui.Application.Workspace;

namespace AzCfg.Ui.Tests.Application.Workspace;

public sealed class ConfigFileTargetsTests
{
    private const string Csproj = "C:/src/App/App.csproj";

    private static ConfigFileInfo File(string name, ConfigFileKind kind, string? env = null) => new($"C:/src/App/{name}", kind, env, true);

    private static LocalTargetBinding Target(LocalTargetKind kind, string? file = null) =>
        new(kind, Csproj, kind == LocalTargetKind.LocalSettings ? LocalFileFormat.FlatDictionary : LocalFileFormat.NestedJson, file);

    private static ProjectBinding Binding(LocalTargetBinding values, LocalTargetBinding secrets) =>
        new("C:/src/App", "app", values, secrets, new Dictionary<string, Uri>());

    [Fact]
    public void IsTarget_AppSettingsBinding_MatchesOnlyItsFile()
    {
        var appSettings = Target(LocalTargetKind.AppSettings);
        Assert.True(ConfigFileTargets.IsTarget(File("appsettings.json", ConfigFileKind.AppSettings), appSettings));
        Assert.False(ConfigFileTargets.IsTarget(File("appsettings.Development.json", ConfigFileKind.AppSettingsEnvironment, "Development"), appSettings));

        var development = Target(LocalTargetKind.AppSettings, "appsettings.Development.json");
        Assert.True(ConfigFileTargets.IsTarget(File("appsettings.development.json", ConfigFileKind.AppSettingsEnvironment, "development"), development));
        Assert.False(ConfigFileTargets.IsTarget(File("appsettings.json", ConfigFileKind.AppSettings), development));
    }

    [Fact]
    public void IsTarget_AppSettingsLocal_MatchesItsRealCasedFile()
    {
        Assert.True(ConfigFileTargets.IsTarget(File("appsettings.Local.json", ConfigFileKind.AppSettingsLocal), Target(LocalTargetKind.AppSettingsLocal)));
        Assert.False(ConfigFileTargets.IsTarget(File("appsettings.json", ConfigFileKind.AppSettings), Target(LocalTargetKind.AppSettingsLocal)));
    }

    [Fact]
    public void Roles_SharedTarget_IsValuesAndSecrets()
    {
        var target = Target(LocalTargetKind.LocalSettings);
        Assert.Equal(["values", "secrets"], ConfigFileTargets.Roles(Binding(target, target), File("local.settings.json", ConfigFileKind.LocalSettings)));
        Assert.Empty(ConfigFileTargets.Roles(null, File("local.settings.json", ConfigFileKind.LocalSettings)));
    }

    [Fact]
    public void TargetOf_NonTarget_IsNull_AndLayerOfGivesItsFileAndRuntime()
    {
        var binding = Binding(Target(LocalTargetKind.AppSettingsLocal), Target(LocalTargetKind.UserSecrets));
        var staging = File("appsettings.Staging.json", ConfigFileKind.AppSettingsEnvironment, "Staging");

        Assert.Null(ConfigFileTargets.TargetOf(binding, staging));
        Assert.Equal(("appsettings.Staging.json", "Staging"), ConfigFileTargets.LayerOf(staging));
        Assert.Equal(("appsettings.json", (string?)null), ConfigFileTargets.LayerOf(File("appsettings.json", ConfigFileKind.AppSettings)));
        Assert.Equal(("appsettings.Qa.json", "Qa"), ConfigFileTargets.LayerOf(File("appsettings.Qa.json", ConfigFileKind.AppSettingsEnvironment)));
        Assert.Null(ConfigFileTargets.LayerOf(File("local.settings.json", ConfigFileKind.LocalSettings)));
    }
}
