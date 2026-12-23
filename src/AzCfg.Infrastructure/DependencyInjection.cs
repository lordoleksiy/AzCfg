using AzCfg.Core.Abstractions;
using AzCfg.Core.Environments;
using AzCfg.Core.Health;
using AzCfg.Core.Layers;
using AzCfg.Core.Map;
using AzCfg.Core.Plans;
using AzCfg.Core.Remotes;
using AzCfg.Core.Security;
using AzCfg.Core.UseCases;
using AzCfg.Infrastructure.Azure;
using AzCfg.Infrastructure.Local;
using AzCfg.Infrastructure.Project;
using AzCfg.Infrastructure.State;
using Azure.Core;
using Azure.Identity;
using Azure.ResourceManager;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddAzCfg(this IServiceCollection services)
    {
        services.AddSingleton<TokenCredential>(_ => new DefaultAzureCredential(new DefaultAzureCredentialOptions
        {
            ExcludeAzureCliCredential = true,
            ExcludeInteractiveBrowserCredential = false,
        }));
        services.AddSingleton<IProjectDetector, CsprojDetector>();
        services.AddSingleton<IProjectSourceProbe, ProjectSourceProbe>();
        services.AddSingleton<IWorkspaceScanner, WorkspaceScanner>();
        services.AddSingleton<ILocalTarget, AppSettingsLocalTarget>();
        services.AddSingleton<ILocalTarget, AppSettingsTarget>();
        services.AddSingleton<ILocalTarget, LocalSettingsTarget>();
        services.AddSingleton<IUserStateStore>(_ => new JsonUserStateStore(JsonUserStateStore.DefaultRoot));
        services.AddSingleton<IProjectManifestStore, FileProjectManifestStore>();
        services.AddSingleton<ISecretStore>(sp =>
        {
            var credential = sp.GetRequiredService<TokenCredential>();
            return new KeyVaultSecretStore(vault => new SecretClient(vault, credential));
        });
        services.AddSingleton<ILocalTarget, UserSecretsTarget>();
        services.AddSingleton<ILocalFileText, LocalFileTextReader>();
        services.AddSingleton(sp => new ArmClient(sp.GetRequiredService<TokenCredential>()));
        services.AddSingleton<IResourceDiscovery, ResourceGraphDiscovery>();
        services.AddSingleton<IConfigStore>(sp => new AppConfigStore(sp.GetRequiredService<TokenCredential>()));
        services.AddSingleton<IAppSettingsStore>(sp => new ArmAppSettingsStore(sp.GetRequiredService<ArmClient>()));
        services.AddSingleton<ISetupService, SetupService>();
        services.AddSingleton<IUserSettingsService, UserSettingsService>();
        services.AddSingleton<IProjectSettingsService, ProjectSettingsService>();
        services.AddSingleton<IEnvironmentResolver, ProfileEnvironmentResolver>();
        services.AddSingleton<ISecretFingerprinter>(sp =>
        {
            // Off the caller's SynchronizationContext: resolved inside a Blazor circuit, the blocking wait would deadlock it.
            var store = sp.GetRequiredService<IUserStateStore>();
            return new HmacSecretFingerprinter(Task.Run(() => store.GetOrCreateFingerprintKeyAsync(CancellationToken.None)).GetAwaiter().GetResult());
        });
        services.AddSingleton<IProjectService, ProjectService>();
        services.AddSingleton<IRemoteConfigProvider, AppServiceSettingsProvider>();
        services.AddSingleton<IMigrationService, MigrationService>();
        services.AddSingleton<SecretFingerprints>();
        services.AddSingleton<ISecretFingerprintCache>(sp => sp.GetRequiredService<SecretFingerprints>());
        services.AddSingleton<ISyncService, SyncService>();
        services.AddSingleton<IPlanFileService, PlanFileService>();
        services.AddSingleton<IConfigComparisonService, ConfigComparisonService>();
        services.AddSingleton<IAzureAccountProbe, AzureAccountProbe>();
        services.AddSingleton<IAccessErrorClassifier, AzureAccessErrorClassifier>();
        services.AddSingleton<ITrackedSettingsReader, GitTrackedSettingsReader>();
        services.AddSingleton<IHealthService, HealthService>();
        services.AddSingleton<IConfigLayersService, ConfigLayersService>();
        services.AddSingleton<IEnvironmentMapService, EnvironmentMapService>();
        return services;
    }
}
