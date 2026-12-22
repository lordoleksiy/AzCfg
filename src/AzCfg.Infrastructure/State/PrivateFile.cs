namespace AzCfg.Infrastructure.State;

/// <summary>
/// Writes state files readable and writable by the owner only. On Linux and macOS the file is created with mode 0600 (not
/// <c>chmod</c>ed after the content is written, so no other user can read it at any moment); a file that already exists is replaced by
/// a new 0600 file, which tightens it. On Windows the per-user profile folder already limits access and nothing changes.
/// </summary>
public static class PrivateFile
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>Writes <paramref name="content"/> to <paramref name="path"/> through a temporary file in the same folder, then moves it into place.</summary>
    public static async Task ReplaceAsync(string path, byte[] content, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await using (var stream = Create(temp))
        {
            await stream.WriteAsync(content, ct);
        }

        File.Move(temp, path, overwrite: true);
    }

    /// <inheritdoc cref="ReplaceAsync"/>
    public static void Replace(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var stream = Create(temp))
        {
            stream.Write(content);
        }

        File.Move(temp, path, overwrite: true);
    }

    private static FileStream Create(string path) => OperatingSystem.IsWindows()
        ? new FileStream(path, FileMode.CreateNew, FileAccess.Write)
        : new FileStream(path, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = OwnerOnly });
}
