namespace AzCfg.Core.Layers;

/// <summary>Kind of a runtime configuration layer (ADR 0017 D6), in .NET load order.</summary>
public enum ConfigLayerKind
{
    /// <summary><c>appsettings.json</c>.</summary>
    AppSettings,

    /// <summary><c>appsettings.{Runtime}.json</c>.</summary>
    AppSettingsEnvironment,

    /// <summary>dotnet user-secrets; loaded only when the runtime environment is <c>Development</c>.</summary>
    UserSecrets,

    /// <summary>A bound local target not already listed (<c>appsettings.local.json</c>, a custom file, <c>local.settings.json</c>).</summary>
    LocalTarget,
}
