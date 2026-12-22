namespace AzCfg.Cli.Shortcuts;

/// <summary>The writer on systems without <c>.lnk</c> files; reaching it is a programming error.</summary>
internal sealed class NoShellLinkWriter : IShellLinkWriter
{
    public void Write(string linkPath, string target, string arguments, string workingDirectory, string description) =>
        throw new PlatformNotSupportedException(".lnk shortcuts exist on Windows only.");
}
