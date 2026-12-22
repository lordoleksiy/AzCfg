using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AzCfg.Cli.Shortcuts;

/// <summary>
/// Writes a <c>.lnk</c> through the <c>WScript.Shell</c> COM object (late bound, no package, no shell command line: the paths are
/// COM property values).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WScriptShellLinkWriter : IShellLinkWriter
{
    public void Write(string linkPath, string target, string arguments, string workingDirectory, string description)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell is not available; cannot create a Windows shortcut.");
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic? link = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
            link = shell.CreateShortcut(linkPath);
            link.TargetPath = target;
            link.Arguments = arguments;
            link.WorkingDirectory = workingDirectory;
            link.Description = description;
            link.IconLocation = target + ",0";
            link.Save();
        }
        finally
        {
            if (link is not null)
            {
                Marshal.FinalReleaseComObject(link);
            }

            Marshal.FinalReleaseComObject(shell);
        }
    }

    /// <summary>The target of an existing shortcut (used by tests and diagnostics).</summary>
    public static string ReadTarget(string linkPath)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell is not available.");
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic link = shell.CreateShortcut(linkPath);
        try
        {
            return (string)link.TargetPath;
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
            Marshal.FinalReleaseComObject(shell);
        }
    }
}
