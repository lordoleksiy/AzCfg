using System.Text.RegularExpressions;
using AzCfg.Core.Model;

namespace AzCfg.Core.Remotes;

/// <summary>
/// Pure rules for selecting a remote (ADR 0014, amendment 2): the primary remote is <see cref="Primary"/> (App Configuration);
/// others are <see cref="ProjectBinding.Remotes"/>, chosen with <c>--remote &lt;name&gt;</c> or the side syntax <c>env@remote</c>.
/// </summary>
public static partial class RemoteResolver
{
    /// <summary>Name of the implicit primary remote (App Configuration of the user's environment).</summary>
    public const string Primary = "appconfig";

    private const string SitesSegment = "/providers/Microsoft.Web/sites/";

    /// <summary>Remote names: lowercase letters, digits and dashes, starting with a letter; never <see cref="Primary"/>.</summary>
    public static bool IsValidName(string name) =>
        NamePattern().IsMatch(name) && !string.Equals(name, Primary, StringComparison.Ordinal);

    /// <summary>Splits <c>env@remote</c> into its parts; no <c>@</c> → remote <c>null</c>.</summary>
    public static (string Environment, string? Remote) SplitSide(string side)
    {
        var at = side.IndexOf('@', StringComparison.Ordinal);
        return at < 0 ? (side, null) : (side[..at], side[(at + 1)..]);
    }

    /// <summary>
    /// Parses <c>&lt;resource-id&gt;[@&lt;slot&gt;]</c> of an App Service / Function App (<c>Microsoft.Web/sites</c>) into a location.
    /// </summary>
    /// <exception cref="ArgumentException">Not a <c>Microsoft.Web/sites</c> resource id, or an empty slot.</exception>
    public static RemoteLocation ParseLocation(string value)
    {
        var (id, slot) = SplitSide(value.Trim());
        var sites = id.IndexOf(SitesSegment, StringComparison.OrdinalIgnoreCase);
        var name = sites < 0 ? "" : id[(sites + SitesSegment.Length)..];
        if (!id.StartsWith("/subscriptions/", StringComparison.OrdinalIgnoreCase) || name.Length == 0 || name.Contains('/', StringComparison.Ordinal)
            || slot is { Length: 0 })
        {
            throw new ArgumentException(
                $"'{value}' is not an App Service / Function App resource id: expected /subscriptions/<id>/resourceGroups/<rg>/providers/Microsoft.Web/sites/<name>[@<slot>].",
                nameof(value));
        }

        return new RemoteLocation(RemoteKind.AppServiceSettings, id, Slot: slot);
    }

    /// <summary>
    /// Returns <paramref name="env"/> with <see cref="ConfigEnvironment.Remote"/> set for <paramref name="remote"/> (case-insensitive);
    /// <c>null</c> or <see cref="Primary"/> returns <paramref name="env"/> unchanged.
    /// </summary>
    /// <exception cref="InvalidOperationException">Unknown remote or no location for the environment; the message names the fix command.</exception>
    public static ConfigEnvironment Resolve(ConfigEnvironment env, ProjectBinding binding, string? remote)
    {
        if (remote is null || string.Equals(remote, Primary, StringComparison.OrdinalIgnoreCase))
        {
            return env;
        }

        var fix = $"azcfg config set project.remote.{remote.ToLowerInvariant()}.{env.Name} <resource-id>[@<slot>]";
        var bound = binding.Remotes?.FirstOrDefault(r => string.Equals(r.Name, remote, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Remote '{remote}' is not bound for this project. Run: {fix}");
        var location = bound.LocationByEnvironment.FirstOrDefault(p => string.Equals(p.Key, env.Name, StringComparison.OrdinalIgnoreCase)).Value
            ?? throw new InvalidOperationException($"Remote '{bound.Name}' has no resource for environment '{env.Name}'. Run: {fix}");

        return env with { Remote = new BoundRemote(bound.Name, location, bound.Keep) };
    }

    [GeneratedRegex("^[a-z][a-z0-9-]*$")]
    private static partial Regex NamePattern();
}
