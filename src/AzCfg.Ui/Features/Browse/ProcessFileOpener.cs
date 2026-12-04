using System.Diagnostics;

namespace AzCfg.Ui.Features.Browse;

/// <summary>Opens the file with the shell's default handler (the editor the user associated with .json).</summary>
public sealed class ProcessFileOpener : IFileOpener
{
    public bool Open(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return process is not null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            return false;
        }
    }
}
