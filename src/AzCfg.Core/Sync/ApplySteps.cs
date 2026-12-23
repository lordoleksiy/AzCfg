using AzCfg.Core.Abstractions;

namespace AzCfg.Core.Sync;

/// <summary>The two steps of applying a <see cref="SyncPlan"/> before App Configuration is written; shared by <c>SyncService</c> and the plan file.</summary>
internal static class ApplySteps
{
    /// <summary>
    /// Throws <see cref="InvalidOperationException"/> with the message of the first <see cref="ApplyGuard"/> blocker, before anything is written.
    /// </summary>
    public static void EnsureConfirmed(SyncPlan plan, ApplyOptions options)
    {
        if (ApplyGuard.Check(plan, options) is [var blocker, ..])
        {
            throw new InvalidOperationException(blocker switch
            {
                ApplyBlocker.Conflicts => "Plan has conflicts; resolve them before applying.",
                ApplyBlocker.VaultChoiceRequired => "Choose a Key Vault first.",
                ApplyBlocker.EnvironmentNotConfirmed => $"Applying to protected environment '{plan.Environment.Name}' requires typing its name.",
                ApplyBlocker.DuplicateLocalKey => $"'{ApplyGuard.DuplicateKeys(plan).Order(StringComparer.Ordinal).First()}' is in both local targets; keep one copy before pushing it.",
                ApplyBlocker.ExistingSecretNotConfirmed => $"'{ApplyGuard.ExistingSecretKeys(plan).Order(StringComparer.Ordinal).First()}' writes a Key Vault secret that already exists (or could not be checked); confirm overwriting existing secrets.",
                ApplyBlocker.GlobalNotSupportedByRemote => $"Remote '{plan.Environment.Remote?.Name}' has no global scope; global keys cannot be written to it.",
                _ => "Plan changes global keys; confirm global changes.",
            });
        }
    }

    /// <summary>
    /// Creates the Key Vault secrets of <see cref="ChangeKind.CreateSecret"/> changes (vault from the URI of <c>After</c>) and returns the
    /// changes to write to App Configuration, where those become Add or Update with the versioned secret URI.
    /// </summary>
    public static async Task<List<Change>> WriteSecretsAsync(ISecretStore secrets, IEnumerable<Change> changes, CancellationToken ct)
    {
        var result = new List<Change>();
        foreach (var change in changes)
        {
            if (change.Kind != ChangeKind.CreateSecret)
            {
                result.Add(change);
                continue;
            }

            var uri = await secrets.SetAsync(SecretVaults.Vault(((Model.ConfigValue.KeyVaultRef)change.After!.Value).SecretUri), change.SecretName!, change.SecretValue!.Reveal(), ct);
            result.Add(new(change.Before is null ? ChangeKind.Add : ChangeKind.Update, change.Before, change.After with { Value = new Model.ConfigValue.KeyVaultRef(uri) }));
        }

        return result;
    }
}
