using AzCfg.Core.Environments;
using AzCfg.Core.Model;
using AzCfg.Core.Remotes;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.Remotes;

namespace AzCfg.Ui.Features.Compare;

/// <summary>Default sides, side names and result texts of Compare mode (§2.6).</summary>
public static class CompareSides
{
    /// <summary>
    /// The selected environment (else <see cref="EnvironmentRules.SelectDefault"/>) on the right; on the left Local when it is the
    /// active one or no environment is active, else the active environment. Null without environments.
    /// </summary>
    public static (CompareSide Left, CompareSide Right)? Default(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, string? selected)
    {
        var right = environments.FirstOrDefault(e => string.Equals(e.Name, selected, StringComparison.OrdinalIgnoreCase))
            ?? EnvironmentRules.SelectDefault(environments, binding);
        if (right is null)
        {
            return null;
        }

        var active = environments.FirstOrDefault(e => EnvironmentRules.IsActive(binding, e));
        return (active is null || active == right ? new CompareSide.Local() : new CompareSide.Environment(active), new CompareSide.Environment(right));
    }

    /// <summary>The environment a side can hold pending edits for: App Configuration, not Local and not an <c>env@remote</c>; else null.</summary>
    public static ConfigEnvironment? EditableEnvironment(CompareSide? side) =>
        side is CompareSide.Environment { Env: { Remote: null } env } ? env : null;

    /// <summary>
    /// What Promote / Transfer proposes: from the active environment (else the first) to the selected one, or to the next in profile
    /// order when the selected one is the source. Null with fewer than two environments.
    /// </summary>
    public static (ConfigEnvironment Source, ConfigEnvironment Target)? TransferDefault(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, string? selected)
    {
        if (environments.Count < 2)
        {
            return null;
        }

        var source = environments.FirstOrDefault(e => EnvironmentRules.IsActive(binding, e)) ?? environments[0];
        var target = environments.FirstOrDefault(e => e != source && string.Equals(e.Name, selected, StringComparison.OrdinalIgnoreCase))
            ?? environments[(environments.ToList().IndexOf(source) + 1) % environments.Count];
        return (source, target);
    }

    /// <summary>The words of <see cref="SecretValueComparison"/>; never a value.</summary>
    public static string SecretValueText(SecretValueComparison comparison) => comparison switch
    {
        SecretValueComparison.Same => "same value",
        SecretValueComparison.Different => "different value",
        _ => "unreadable",
    };

    /// <summary>"Local", the environment name, or <c>env@remote</c> (<see cref="ConfigEnvironment.DisplayName"/>).</summary>
    public static string Name(CompareSide side) => side is CompareSide.Environment e ? e.Env.DisplayName : "Local";

    /// <summary>
    /// The sides a picker offers: Local, every environment and <c>env@remote</c> for every remote bound for that environment; the value
    /// of an option is <see cref="Name"/>.
    /// </summary>
    public static IReadOnlyList<CompareSide> Options(ProjectBinding binding, IReadOnlyList<ConfigEnvironment> environments, IRemoteService remotes)
    {
        List<CompareSide> sides = [new CompareSide.Local()];
        foreach (var env in environments)
        {
            sides.Add(new CompareSide.Environment(env));
            foreach (var option in remotes.Options(binding, env.Name).Where(o => o.Name is not null && o.IsBound))
            {
                sides.Add(new CompareSide.Environment(remotes.Resolve(binding, env, option.Name)));
            }
        }

        return sides;
    }

    /// <summary>The side an option <paramref name="value"/> (<see cref="Name"/>) stands for; Local for an unknown or empty one.</summary>
    public static CompareSide Parse(ProjectBinding? binding, IReadOnlyList<ConfigEnvironment> environments, IRemoteService remotes, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return new CompareSide.Local();
        }

        var (name, remote) = RemoteResolver.SplitSide(value);
        if (environments.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } env)
        {
            return new CompareSide.Local();
        }

        return new CompareSide.Environment(remote is null || binding is null ? env : remotes.Resolve(binding, env, remote));
    }

    /// <summary>
    /// What the result of <paramref name="row"/> means; secrets are "same/different secret value" against local files (fingerprints)
    /// and "secret reference · values not compared" between environments (names).
    /// </summary>
    public static string Describe(CompareRow row, CompareSide left, CompareSide right)
    {
        if (row.SecretValues is { } values)
        {
            return $"{SecretValueText(values)} (both secrets were read and compared)";
        }

        var secret = row.Left?.IsSecret == true || row.Right?.IsSecret == true;
        var byName = left is CompareSide.Environment && right is CompareSide.Environment;
        return (row.Result, secret, byName) switch
        {
            (CompareResult.OnlyLeft, _, _) => $"Only in {Name(left)}",
            (CompareResult.OnlyRight, _, _) => $"Only in {Name(right)}",
            (CompareResult.Same, false, _) => "Same value",
            (CompareResult.Different, false, _) => "Different values",
            (CompareResult.Same, true, false) => "Same secret value",
            (CompareResult.Different, true, false) => "Different secret value",
            (CompareResult.Same, true, true) => "Same secret reference · values not compared",
            _ => "Different secret reference · values not compared",
        };
    }
}
