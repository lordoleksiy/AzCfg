namespace AzCfg.Core.Model;

public enum ConfigFileKind
{
    AppSettings,
    AppSettingsEnvironment,
    AppSettingsLocal,
    LocalSettings,
    UserSecrets,

    /// <summary>
    /// The <c>azcfg.json</c> that applies to the project (searched from the project folder up to the git root); its path may be
    /// an ancestor folder.
    /// </summary>
    Manifest,
}
