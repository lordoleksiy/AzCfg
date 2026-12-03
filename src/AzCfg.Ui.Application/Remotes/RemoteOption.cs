namespace AzCfg.Ui.Application.Remotes;

/// <summary>
/// One entry of the project header's remote picker (ADR 0014 amendment 3). <see cref="Name"/> <c>null</c> = App Configuration;
/// else a bound remote, <see cref="AppName"/> = its app (with <c>/slot</c>) for the environment, <c>null</c> and
/// <see cref="IsBound"/> false when the remote has no resource for that environment.
/// </summary>
public sealed record RemoteOption(string? Name, string DisplayName, string? AppName, bool IsBound);
