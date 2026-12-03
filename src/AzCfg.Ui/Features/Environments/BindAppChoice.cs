using AzCfg.Core.Model;

namespace AzCfg.Ui.Features.Environments;

/// <summary>The result of <see cref="BindAppDialog"/>: the app, the environment it belongs to and the remote name it is saved under.</summary>
public sealed record BindAppChoice(AzureResource App, string Environment, string Remote);
