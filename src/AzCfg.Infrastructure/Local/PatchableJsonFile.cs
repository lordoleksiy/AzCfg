using AzCfg.Core.Model;

namespace AzCfg.Infrastructure.Local;

/// <summary>
/// What every patchable JSON local target shares (ADR 0019 D1): the patch check, the in-place patch through <see cref="JsonPatcher"/>
/// with the hash guard, creation of a missing file, and the atomic write (a temp file in the same folder moved over the target).
/// </summary>
internal static class PatchableJsonFile
{
    public static async Task<PatchCheck> CheckAsync(string? path, string? section, CancellationToken ct)
    {
        if (path is null || !File.Exists(path))
        {
            return PatchCheck.Ok;
        }

        byte[] content;
        try
        {
            content = await File.ReadAllBytesAsync(path, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return PatchCheck.Blocked($"{Path.GetFileName(path)} cannot be read.");
        }

        var check = JsonPatcher.Check(content, section);
        return check.CanPatch ? check : PatchCheck.Blocked($"{Path.GetFileName(path)} cannot be patched in place: {check.Reason}.");
    }

    /// <summary>
    /// Verifies the expected stamp of <paramref name="stampPath"/>, then patches <paramref name="readPath"/> in place; a missing file
    /// (<paramref name="readPath"/> <c>null</c> or absent) is created at <paramref name="createPath"/> from the set values by
    /// <paramref name="create"/> when the patch sets any.
    /// </summary>
    public static async Task PatchAsync(
        string? readPath,
        string stampPath,
        Func<string> createPath,
        LocalPatch patch,
        string? section,
        Func<IReadOnlyList<LocalValue>, byte[]> create,
        CancellationToken ct)
    {
        await LocalFileStamps.VerifyAsync(stampPath, patch.ExpectedStamp, ct);
        if (readPath is null || !File.Exists(readPath))
        {
            if (patch.Set.Count > 0)
            {
                await CreateAsync(createPath(), create(patch.Set), ct);
            }

            return;
        }

        var content = await File.ReadAllBytesAsync(readPath, ct);
        var patched = JsonPatcher.Apply(content, patch, section);
        if (!ReferenceEquals(patched, content))
        {
            await WriteAtomicallyAsync(readPath, patched, ct);
        }
    }

    /// <summary>Creates the file (and its folder) atomically.</summary>
    public static Task CreateAsync(string path, byte[] content, CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        return WriteAtomicallyAsync(path, content, ct);
    }

    /// <summary>Writes a temp file next to <paramref name="path"/> and moves it over the target, so a failure never leaves a half-written file.</summary>
    public static async Task WriteAtomicallyAsync(string path, byte[] content, CancellationToken ct)
    {
        var temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temp, content, ct);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
