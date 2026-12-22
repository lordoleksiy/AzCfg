using System.Text;

namespace AzCfg.Core.Sync;

/// <summary>
/// Where the local side of a push comes from. The library default is <see cref="LocalFiles"/> (push from
/// the bound local targets); <c>edit</c> is a push with <see cref="EditedJson"/> as the source.
/// </summary>
public abstract record PushSource
{
    /// <summary>
    /// Push from the local files bound in <c>ProjectBinding</c> (the default), skipping ignored keys (ADR 0008). By default
    /// an upsert: local deletions are not deleted remotely but reported as <see cref="SyncWarningKind.DeleteSkipped"/>;
    /// <paramref name="Delete"/> also plans them as deletes. <paramref name="KeepLocal"/> = conflicting keys planned as
    /// "keep local" (ADR 0013): their base is taken from the remote, in memory only — nothing is saved until the plan is applied.
    /// <paramref name="IncludeLocalOnly"/> = <see cref="KeySelector"/> patterns (<c>--key</c>, or the exact keys a UI checked) that
    /// select unmanaged keys of a tracked <c>appsettings*.json</c> (<see cref="SyncPlan.LocalOnly"/>) into the plan as adds
    /// (ADR 0017 D3); <c>null</c> or empty selects none. <paramref name="DeleteGlobal"/> = <see cref="KeySelector"/> patterns; with
    /// <paramref name="Delete"/>, a global key deleted locally is planned as a delete only when a pattern starting with <c>global:</c>
    /// matches it (ADR 0018 D3), else it is reported as <see cref="SyncWarningKind.DeleteSkipped"/>.
    /// <paramref name="KeepPlain"/> = <see cref="KeySelector"/> patterns of new secret-like keys of a shared values/secrets target
    /// that are pushed as plain values instead of new Key Vault secrets (ADR 0018 amendment 1).
    /// <paramref name="SecretChoices"/> = per new secret, "create" or "link to this existing secret" instead of the default
    /// (ADR 0018 amendment 2, B3).
    /// </summary>
    public sealed record LocalFiles(
        bool Delete = false,
        IReadOnlySet<string>? KeepLocal = null,
        IReadOnlyList<string>? IncludeLocalOnly = null,
        IReadOnlyList<string>? DeleteGlobal = null,
        IReadOnlyList<string>? KeepPlain = null,
        IReadOnlyList<SecretChoice>? SecretChoices = null) : PushSource;

    /// <summary>
    /// Push from developer-edited JSON (<c>azcfg edit</c>, UI drafts). <paramref name="BaseJson"/> = the edit JSON the edit
    /// started from. With <paramref name="BaseJson"/>, <c>PlanPushAsync</c> uses it (parsed with <c>FromEditJson</c> and the
    /// known secrets) as the 3-way base instead of the current remote: Azure changes made after the export are not
    /// reverted, keys changed on both sides become conflicts. Without <paramref name="BaseJson"/> the behaviour is
    /// unchanged (base = current remote). <see cref="object.ToString"/> never prints either JSON (it may hold secret values).
    /// </summary>
    public sealed record EditedJson(string Json, string? BaseJson = null) : PushSource
    {
        protected override bool PrintMembers(StringBuilder builder)
        {
            builder.Append(nameof(Json)).Append(" = ***, ").Append(nameof(BaseJson)).Append(" = ").Append(BaseJson is null ? "null" : "***");
            return true;
        }
    }

    /// <summary>
    /// Push from a developer-edited promote projection (<c>azcfg promote</c>): keys copied from
    /// <see cref="FromEnvironment"/> that are missing in the target environment, edited for it.
    /// <see cref="object.ToString"/> never prints the JSON (it may hold secret values).
    /// </summary>
    public sealed record Promote(string Json, string FromEnvironment) : PushSource
    {
        /// <summary>
        /// The target environment's edit JSON (<c>ExportJsonAsync</c>) read before the edit (ADR 0018 amendment 2, B5). With it, existing keys
        /// may change and <c>@global</c> is planned; a key missing in <see cref="Json"/> is never deleted. <c>null</c> = only new service keys.
        /// </summary>
        public string? BaseJson { get; init; }

        protected override bool PrintMembers(StringBuilder builder)
        {
            builder.Append(nameof(Json)).Append(" = ***, ").Append(nameof(FromEnvironment)).Append(" = ").Append(FromEnvironment);
            return true;
        }
    }
}
