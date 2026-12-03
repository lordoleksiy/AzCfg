using Azure.Core;
using Azure.ResourceManager;
using Azure.ResourceManager.AppService;
using Azure.ResourceManager.AppService.Models;

namespace AzCfg.Infrastructure.Azure;

/// <summary>The real <see cref="IArmAppSettingsClient"/> over <c>Azure.ResourceManager.AppService</c>.</summary>
internal sealed class ArmAppSettingsClient(ArmClient arm) : IArmAppSettingsClient
{
    public async Task<IReadOnlyDictionary<string, string>> ListAsync(string resourceId, string? slot, CancellationToken ct)
    {
        var dictionary = slot is null
            ? (await arm.GetWebSiteResource(new ResourceIdentifier(resourceId)).GetApplicationSettingsAsync(ct)).Value
            : (await arm.GetWebSiteSlotResource(SlotId(resourceId, slot)).GetApplicationSettingsSlotAsync(ct)).Value;
        return new Dictionary<string, string>(dictionary.Properties, StringComparer.Ordinal);
    }

    public async Task UpdateAsync(string resourceId, string? slot, IReadOnlyDictionary<string, string> settings, CancellationToken ct)
    {
        var dictionary = new AppServiceConfigurationDictionary();
        foreach (var (key, value) in settings)
        {
            dictionary.Properties[key] = value;
        }

        if (slot is null)
        {
            await arm.GetWebSiteResource(new ResourceIdentifier(resourceId)).UpdateApplicationSettingsAsync(dictionary, ct);
        }
        else
        {
            await arm.GetWebSiteSlotResource(SlotId(resourceId, slot)).UpdateApplicationSettingsSlotAsync(dictionary, ct);
        }
    }

    private static ResourceIdentifier SlotId(string resourceId, string slot) => new($"{resourceId.TrimEnd('/')}/slots/{slot}");
}
