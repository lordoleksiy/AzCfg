namespace AzCfg.Ui.Application.Sync;

public enum ApplyBlock
{
    NothingSelected,
    Conflicts,
    VaultChoiceRequired,
    EnvironmentNotConfirmed,
    GlobalNotConfirmed,
    DuplicateLocalKey,
    ExistingSecretNotConfirmed,
}
