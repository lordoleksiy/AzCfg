using AzCfg.Core.Model;

namespace AzCfg.Core.Conventions;

/// <summary>
/// Hard-coded, not configurable target conventions (ADR 0017 D7; ADR 0012 "Never": no convention profiles).
/// Functions → values and secrets in <c>local.settings.json</c> (Core Tools reads only that file); web/worker → values in
/// git-ignored <c>appsettings.local.json</c>, secrets in user-secrets; a library → none.
/// </summary>
public static class TargetConventions
{
    public static TargetRecommendation? Recommend(ProjectInfo project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var csproj = project.CsprojPath;
        return project.Kind switch
        {
            ProjectKind.Functions => new(
                Local(LocalTargetKind.LocalSettings),
                Local(LocalTargetKind.LocalSettings),
                "Azure Functions read local settings only from local.settings.json."),
            ProjectKind.Web or ProjectKind.Worker => new(
                Local(LocalTargetKind.AppSettingsLocal),
                Local(LocalTargetKind.UserSecrets),
                "Values in git-ignored appsettings.local.json, secrets in user-secrets outside the repository."),
            _ => null,
        };

        LocalTargetBinding Local(LocalTargetKind kind) =>
            new(kind, csproj, kind == LocalTargetKind.LocalSettings ? LocalFileFormat.FlatDictionary : LocalFileFormat.NestedJson);
    }
}
