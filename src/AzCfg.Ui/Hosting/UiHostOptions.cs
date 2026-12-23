using AzCfg.Infrastructure.State;
using Microsoft.Extensions.Configuration;

namespace AzCfg.Ui.Hosting;

/// <summary>
/// Command-line options of the UI host, bound from the configuration keys <c>port</c>, <c>no-browser</c>, <c>demo</c>
/// <c>state-root</c>, <c>open</c> and <c>open-default</c>. <see cref="Demo"/>: null (real Azure), <c>"full"</c> or <c>"empty"</c>.
/// </summary>
public sealed class UiHostOptions
{
    public int Port { get; set; }

    [ConfigurationKeyName("no-browser")]
    public bool NoBrowser { get; set; }

    /// <summary>Print the login URL as one JSON line <c>{ "url": … }</c> instead of a bare URL (<c>azcfg ui --json</c>).</summary>
    public bool Json { get; set; }

    public string? Demo { get; set; }

    /// <summary>The full path of <c>azcfg ui [PATH]</c> (1.4.1): opened as the workspace; ignored by the demo.</summary>
    public string? Open { get; set; }

    /// <summary><see cref="Open"/> is the current directory (no <c>PATH</c> given): it is opened only when it is a .NET folder.</summary>
    [ConfigurationKeyName("open-default")]
    public bool OpenIsDefault { get; set; }

    /// <summary>The full path of the plan file of <c>azcfg ui --review FILE</c> (ADR 0024 D7); also works in the demo.</summary>
    public string? Review { get; set; }

    [ConfigurationKeyName("state-root")]
    public string StateRoot { get; set; } = JsonUserStateStore.DefaultRoot;
}
