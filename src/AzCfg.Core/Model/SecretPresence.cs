namespace AzCfg.Core.Model;

/// <summary>Whether a Key Vault secret exists and can be read (ADR 0018 amendment 2, B4); never its value.</summary>
public enum SecretPresence { Missing, Enabled, Disabled }
