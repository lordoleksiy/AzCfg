namespace AzCfg.Ui.Features.Browse;

/// <summary>Opens a local file of the project in the user's editor ("Open in IDE"); the path is built server-side from a bound target, never from client input.</summary>
public interface IFileOpener
{
    /// <summary>Returns false when the file does not exist or could not be started.</summary>
    bool Open(string path);
}
