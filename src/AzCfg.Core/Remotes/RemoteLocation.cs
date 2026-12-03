namespace AzCfg.Core.Remotes;

/// <summary>
/// Where a remote lives for one environment (ADR 0014). <see cref="Address"/> is the App Configuration endpoint or the
/// ARM resource id of the App Service / Function App; <see cref="Slot"/> is a deployment slot (<c>null</c> = production).
/// </summary>
public sealed record RemoteLocation(RemoteKind Kind, string Address, string? Label = null, string? Slot = null);
