namespace AzCfg.Cli.Shortcuts;

/// <summary>What <c>azcfg ui --install-shortcut</c> / <c>--remove-shortcut</c> did (serialized camelCase).</summary>
public enum ShortcutAction
{
    Installed,
    Removed,

    /// <summary>Nothing to remove: success, not an error.</summary>
    NotInstalled,
}
