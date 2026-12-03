using AzCfg.Core.Model;

namespace AzCfg.Core.Sync;

/// <summary>
/// <c>{"@kv": "name"}</c> without <c>"value"</c> in edit JSON: a reference to an existing secret (ADR 0018 D2). <see cref="Name"/> is a
/// secret name or an absolute <c>https</c> secret URI.
/// </summary>
public sealed record SecretReference(string Key, ConfigScope Scope, string Name);
