using AzCfg.Core.Model;
using AzCfg.Ui.Application.Operations;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>
/// The secret names a picker offers for one environment's vault: the enabled ones only (a disabled secret cannot be linked), never a value.
/// <see cref="Error"/> says why the vault could not be listed (failure, or no vault known yet); the picker then stays free text and Core checks
/// the typed name when the change is planned.
/// </summary>
public sealed record SecretNameChoices(IReadOnlyList<string> Names, string? Error)
{
    /// <summary>The names of <paramref name="env"/>'s vault through <paramref name="catalog"/>, run as a read operation named for <paramref name="env"/>; <paramref name="refresh"/> lists the vault again.</summary>
    public static async Task<SecretNameChoices> LoadAsync(IOperationRunner runner, ISecretNameCatalog catalog, ProjectBinding binding, ConfigEnvironment env, CancellationToken ct, bool refresh = false)
    {
        var result = await runner.RunAsync($"List secret names of {env.DisplayName}", OperationKind.Read, c => catalog.GetAsync(binding, env, refresh, c), ct);
        return result switch
        {
            OperationResult<SecretNameList>.Success { Value.Vault: null } => new([], $"no Key Vault is known for {env.DisplayName} yet"),
            OperationResult<SecretNameList>.Success { Value: var list } => new([.. list.Names.Where(n => n.Enabled).Select(n => n.Name)], null),
            OperationResult<SecretNameList>.Failed failed => new([], failed.Message),
            _ => new([], "listing was cancelled"),
        };
    }

    /// <summary>The listed name that equals <paramref name="name"/> (case-insensitive), else <c>null</c>.</summary>
    public string? Find(string? name) => name is null ? null : Names.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
}
