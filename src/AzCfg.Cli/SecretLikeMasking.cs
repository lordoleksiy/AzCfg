using System.Reflection;
using System.Text.Json.Serialization.Metadata;
using AzCfg.Core.Model;
using AzCfg.Core.Security;
using AzCfg.Core.Sync;

namespace AzCfg.Cli;

/// <summary>
/// The one rule of ADR 0018 amendment 1 (A1): a plain value under a key that <see cref="SecretLikeKey.IsSecretLike"/> is shown as
/// <c>"***"</c> in plan and diff output, whichever side it is on. <see cref="Modifier"/> applies it to every serialized
/// <see cref="ConfigValue"/>, <see cref="StateValue"/> and <see cref="ComparisonValue"/> of a type that has a string <c>Key</c>
/// (so before/after, local/remote and conflicts are all covered); <see cref="Show"/> is the same rule for text. Output only: plans and
/// edit documents in memory keep the value.
/// </summary>
internal static class SecretLikeMasking
{
    public const string Mask = "***";

    public static string? Show(string key, string? plain) => plain is not null && SecretLikeKey.IsSecretLike(key) ? Mask : plain;

    public static void Modifier(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object || info.Type.GetProperty("Key", typeof(string)) is not { } keyProperty)
        {
            return;
        }

        foreach (var property in info.Properties)
        {
            if (property.Get is not { } get || property.PropertyType is not { } type)
            {
                continue;
            }

            if (type == typeof(ConfigValue))
            {
                property.Get = o => get(o) is ConfigValue.Plain && IsSecretLike(keyProperty, o) ? new ConfigValue.Plain(Mask) : get(o);
            }
            else if (type == typeof(StateValue))
            {
                property.Get = o => get(o) is StateValue.Plain && IsSecretLike(keyProperty, o) ? new StateValue.Plain(Mask) : get(o);
            }
            else if (type == typeof(ComparisonValue))
            {
                property.Get = o => get(o) is ComparisonValue { IsSecret: false, Plain: not null } value && IsSecretLike(keyProperty, o) ? value with { Plain = Mask } : get(o);
            }
        }
    }

    private static bool IsSecretLike(PropertyInfo key, object owner) => key.GetValue(owner) is string text && SecretLikeKey.IsSecretLike(text);
}
