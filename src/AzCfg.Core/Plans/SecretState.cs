using AzCfg.Core.Model;

namespace AzCfg.Core.Plans;

/// <summary>What one listing of a vault says about a secret: <see cref="Exists"/> is <c>null</c> when the vault could not be listed. Never a value.</summary>
internal sealed record SecretState(bool? Exists, bool Enabled, DateTimeOffset? UpdatedOn)
{
    public static SecretState Unknown { get; } = new(null, false, null);

    public SecretPresence? Presence => Exists switch
    {
        null => null,
        false => SecretPresence.Missing,
        true => Enabled ? SecretPresence.Enabled : SecretPresence.Disabled,
    };
}
