using System.Text.RegularExpressions;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;

namespace AzCfg.Ui.Features.Project;

/// <summary>Display texts and name defaults of App Service / Function App remotes (ADR 0014 amendment 3).</summary>
public static partial class RemoteLabels
{
    /// <summary>The app name of the environment's remote (with <c>/slot</c>); <c>null</c> for App Configuration.</summary>
    public static string? AppName(ConfigEnvironment env) => env.Remote is { } remote ? AppName(remote.Location) : null;

    public static string AppName(RemoteLocation location)
    {
        var name = location.Address[(location.Address.LastIndexOf('/') + 1)..];
        return location.Slot is null ? name : $"{name}/{location.Slot}";
    }

    /// <summary>"Azure · env" for App Configuration, "App settings · app" for a remote.</summary>
    public static string AzureLabel(ConfigEnvironment env) => AppName(env) is { } app ? $"App settings · {app}" : $"Azure · {env.Name}";

    /// <summary>Default remote name: the app name lowercased, invalid characters → <c>-</c>, a trailing <c>-{environment}</c> removed.</summary>
    public static string DefaultName(string appName, string environment)
    {
        var name = Invalid().Replace(appName.ToLowerInvariant(), "-").Trim('-');
        var suffix = "-" + Invalid().Replace(environment.ToLowerInvariant(), "-");
        if (name.EndsWith(suffix, StringComparison.Ordinal) && name.Length > suffix.Length)
        {
            name = name[..^suffix.Length];
        }

        name = name.TrimStart('-', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        return name.Length == 0 ? "app" : name;
    }

    [GeneratedRegex("[^a-z0-9-]")]
    private static partial Regex Invalid();
}
