using System.Text.RegularExpressions;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Security;

namespace AzCfg.Core.Plans;

/// <summary>Rules every <see cref="PlanFile"/> must satisfy, whether it is read or written (ADR 0024 D1, D2). Messages name rows and keys, never values.</summary>
internal static partial class PlanFileValidator
{
    [GeneratedRegex("^[0-9A-Za-z-]{1,127}$")]
    private static partial Regex SecretNamePattern();

    /// <summary>Key Vault secret names (a name, never a URI).</summary>
    public static bool IsSecretName(string? name) => name is not null && SecretNamePattern().IsMatch(name);

    /// <summary>The row, as the file alone shows it, is a secret: <c>sensitive</c>, a secret-like key or a reference (D2).</summary>
    public static bool ShowsSensitive(PlanFileRow row) => row.Sensitive || row.Operation == PlanOperation.Reference || SecretLikeKey.IsSecretLike(row.Key);

    public static void Validate(PlanFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (string.IsNullOrWhiteSpace(file.Service) || file.Service.Contains(':', StringComparison.Ordinal))
        {
            throw new PlanFileException("'service' must be a service name without ':'.");
        }

        if (file.Source is { } source)
        {
            Side(source, "source");
        }

        Side(file.Target, "target");
        if (file.Changes is null)
        {
            throw new PlanFileException("'changes' is missing.");
        }

        HashSet<ScopedKey> seen = [];
        for (var i = 0; i < file.Changes.Count; i++)
        {
            Row(file.Changes[i], $"changes[{i}]", seen);
        }
    }

    private static void Side(PlanFileSide side, string path)
    {
        if (string.IsNullOrWhiteSpace(side.Environment))
        {
            throw new PlanFileException($"'{path}.environment' must not be empty.");
        }

        if (side.Store is not { IsAbsoluteUri: true } store || store.Scheme != Uri.UriSchemeHttps)
        {
            throw new PlanFileException($"'{path}.store' must be an absolute https URI.");
        }

        if (side.Label is { Length: 0 })
        {
            throw new PlanFileException($"'{path}.label' must not be empty (leave it out for no label).");
        }
    }

    private static void Row(PlanFileRow row, string path, HashSet<ScopedKey> seen)
    {
        if (string.IsNullOrWhiteSpace(row.Key))
        {
            throw new PlanFileException($"'{path}.key' must not be empty.");
        }

        var where = $"'{path}' (key '{row.Key}')";
        if (!Enum.IsDefined(row.Scope) || !Enum.IsDefined(row.Operation))
        {
            throw new PlanFileException($"{where} has an unknown scope or operation.");
        }

        if (!seen.Add(row.Id))
        {
            throw new PlanFileException($"{where}: the key appears twice in the {(row.Scope == ConfigScope.Global ? "global" : "service")} scope.");
        }

        if (row.Operation != PlanOperation.Set && row.Value is not null)
        {
            throw new PlanFileException($"{where}: only a 'set' row can have a value.");
        }

        if (row.Operation == PlanOperation.Reference && row.SecretName is null)
        {
            throw new PlanFileException($"{where}: a 'reference' row needs 'secretName'.");
        }

        if (row.SecretName is not null && !IsSecretName(row.SecretName))
        {
            throw new PlanFileException($"{where}: 'secretName' must be a Key Vault secret name (letters, digits and '-', up to 127), not a URI.");
        }

        if (row.Vault is not null && (row.Vault.Contains('/', StringComparison.Ordinal) || Uri.CheckHostName(row.Vault) != UriHostNameType.Dns))
        {
            throw new PlanFileException($"{where}: 'vault' must be a host name such as 'kv-shop.vault.azure.net'.");
        }

        if (row.Value is not null && ShowsSensitive(row))
        {
            throw new PlanFileException($"{where}: the row is a secret, and a plan file never holds a secret value; leave 'value' null.");
        }

        var expected = row.Expected ?? throw new PlanFileException($"{where}: 'expected' is missing.");
        if (expected.Exists && string.IsNullOrEmpty(expected.ETag))
        {
            throw new PlanFileException($"{where}: 'expected.exists' is true, so 'expected.etag' is required.");
        }

        if (!expected.Exists && expected.ETag is not null)
        {
            throw new PlanFileException($"{where}: 'expected.exists' is false, so 'expected.etag' must be left out.");
        }

        if (expected.Secret is { } secret && !IsSecretName(secret.Name))
        {
            throw new PlanFileException($"{where}: 'expected.secret.name' must be a Key Vault secret name, not a URI.");
        }
    }
}
