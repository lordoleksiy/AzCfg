namespace AzCfg.Core.Sync;

/// <summary>
/// Result of parsing edit JSON: the local <see cref="ConfigState"/>, the secrets that carry a value and the references to
/// existing secrets (<c>{"@kv": "name"}</c> without <c>"value"</c>, ADR 0018 D2).
/// </summary>
public sealed record ParsedEditJson(ConfigState State, IReadOnlyList<NewSecret> NewSecrets)
{
    public IReadOnlyList<SecretReference> References { get; init; } = [];
}
