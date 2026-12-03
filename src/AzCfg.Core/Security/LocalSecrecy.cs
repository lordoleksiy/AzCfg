using AzCfg.Core.Model;

namespace AzCfg.Core.Security;

/// <summary>
/// Whether a local value is shown masked (ADR 0018 D5): it was read from the separate secrets target, or from a shared
/// values/secrets target (<c>local.settings.json</c>) under a secret-like key (<see cref="SecretLikeKey"/>). Display masking only:
/// how sync types a value is decided elsewhere. Shared by the configuration layers and the UI.
/// </summary>
public static class LocalSecrecy
{
    public static bool IsMasked(string key, LocalTargetBinding? source, ProjectBinding binding)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(binding);

        if (source is null || source != binding.SecretsTarget)
        {
            return false;
        }

        return binding.SecretsTarget != binding.ValuesTarget || SecretLikeKey.IsSecretLike(key);
    }
}
