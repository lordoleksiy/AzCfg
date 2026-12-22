namespace AzCfg.Cli.Shortcuts;

/// <summary>Creates or removes the per-user launch shortcut of <c>azcfg ui</c> (ADR 0023 D10).</summary>
public interface IShortcutInstaller
{
    /// <summary>Writes the shortcut(s), overwriting existing ones. Throws <see cref="InvalidOperationException"/> when the tool shim is not found.</summary>
    ShortcutResult Install();

    /// <summary>Deletes the shortcut(s); none present is <see cref="ShortcutAction.NotInstalled"/>.</summary>
    ShortcutResult Remove();
}
