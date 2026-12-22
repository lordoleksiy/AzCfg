namespace AzCfg.Cli.Shortcuts;

/// <summary>Writes a Windows <c>.lnk</c> file; separate so the installer can be tested on any OS.</summary>
public interface IShellLinkWriter
{
    void Write(string linkPath, string target, string arguments, string workingDirectory, string description);
}
