using System.Security.Cryptography;
using AzCfg.Core.Model;

namespace AzCfg.Infrastructure.Local;

/// <summary>Stamps of local files (ADR 0019): SHA-256 of the bytes, <c>null</c> for a missing file; the name is the file name only.</summary>
internal static class LocalFileStamps
{
    public static async Task<LocalFileStamp> ReadAsync(string path, CancellationToken ct) =>
        new(Path.GetFileName(path), File.Exists(path) ? Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path, ct))) : null);

    /// <summary>Throws <see cref="InvalidOperationException"/> naming the file when it differs from <paramref name="expected"/>.</summary>
    public static async Task VerifyAsync(string path, LocalFileStamp? expected, CancellationToken ct)
    {
        if (expected is not null && await ReadAsync(path, ct) != expected with { FileName = Path.GetFileName(path) })
        {
            throw new InvalidOperationException($"{Path.GetFileName(path)} changed outside azcfg; reload it before writing.");
        }
    }
}
