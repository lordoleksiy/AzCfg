using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Features.Sync;

/// <summary>Labels and CSS classes of the Sync rows.</summary>
public static class SyncText
{
    public static string Kind(ChangeKind kind) => kind switch
    {
        ChangeKind.Add => "Add",
        ChangeKind.Update => "Update",
        ChangeKind.Delete => "Delete",
        _ => "Secret",
    };

    /// <summary>Kind text of a row: "Add secret" for a new secret, "Add reference" / "Update reference" for a Key Vault reference (ADR 0018).</summary>
    public static string Kind(ChangeRow row) => row switch
    {
        { Kind: ChangeKind.CreateSecret } => "Add secret",
        { IsReference: true, Kind: ChangeKind.Add } => "Add reference",
        { IsReference: true, Kind: ChangeKind.Update } => "Update reference",
        _ => Kind(row.Kind),
    };

    /// <summary>What happens to a secret (ADR 0018 amendment 2, B1).</summary>
    public static string Action(SecretAction action) => action switch
    {
        SecretAction.NewSecret => "New secret",
        SecretAction.NewVersion => "New version",
        _ => "Link to existing secret",
    };

    public static string KindClass(ChangeKind kind) => kind switch
    {
        ChangeKind.Add => "added",
        ChangeKind.Delete => "deleted",
        _ => "modified",
    };

    public static string Kind(DiffKind kind) => kind switch
    {
        DiffKind.RemoteAdded => "Add",
        DiffKind.RemoteDeleted => "Delete",
        DiffKind.Conflict => "Conflict",
        _ => "Update",
    };

    public static string Block(ApplyBlock block) => block switch
    {
        ApplyBlock.NothingSelected => "Nothing selected",
        ApplyBlock.Conflicts => "Resolve the conflicts of the selected keys first",
        ApplyBlock.VaultChoiceRequired => "New secrets need a vault: Choose vault…",
        ApplyBlock.EnvironmentNotConfirmed => "Confirmation needed: type the environment name",
        ApplyBlock.DuplicateLocalKey => "A selected key is in both local files; keep one copy before pushing it",
        ApplyBlock.ExistingSecretNotConfirmed => "Confirmation needed: a selected change writes a Key Vault secret that already exists",
        _ => "Confirmation needed: global keys",
    };
}
