using System.Text.Json.Serialization;
using AzCfg.Core.Model;

namespace AzCfg.Core.Sync;

public enum ChangeKind { Add, Update, Delete, CreateSecret }

/// <summary>One planned change. The secret fields (ADR 0018 amendment 2) name the vault and the secret, never a value.</summary>
public sealed record Change(ChangeKind Kind, ConfigEntry? Before, ConfigEntry? After, string? SecretName = null, SecretString? SecretValue = null)
{
    /// <summary>What happens to the secret; <c>null</c> for a change that has none, or while no vault is known.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SecretAction? SecretAction { get; init; }

    /// <summary>Host of the secret's vault (<c>name.vault.azure.net</c>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Vault { get; init; }

    /// <summary>The locally deleted key whose secret this new key references: a rename pair. Its delete stays a separate change.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RenamedFrom { get; init; }

    /// <summary>The key of a new secret that still waits for a vault (no <see cref="Before"/> and no <see cref="After"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PendingKey { get; init; }

    /// <summary>The scope of <see cref="PendingKey"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ConfigScope? PendingScope { get; init; }
}
