namespace AzCfg.Ui.Demo;

/// <summary>ARM resource ids of the demo's apps (<see cref="DemoAzure.Populate"/>): two bound, <see cref="NotifyFunctionsId"/> discoverable only.</summary>
public sealed record DemoApps(string OrdersFunctionsId, string StorefrontWebId, string NotifyFunctionsId);
