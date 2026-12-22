using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;

namespace AzCfg.Infrastructure.State;

/// <summary>
/// File-based <see cref="IUserStateStore"/> under <paramref name="root"/>: profile.json, projects.json (keyed by
/// full repo path), snapshots/&lt;repo-hash&gt;/&lt;env&gt;.json and fingerprint.key. Missing files load as <c>null</c>;
/// writes go through a temp file and an atomic move. Writes and the read-modify-write of bindings are serialized
/// in-process by a lock; concurrent processes are not coordinated.
/// </summary>
public sealed class JsonUserStateStore(string root) : IUserStateStore
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultRoot { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "azcfg");

    public Task<UserProfile?> LoadProfileAsync(CancellationToken ct) => ReadAsync<UserProfile>(Path.Combine(root, "profile.json"), ct);

    public Task SaveProfileAsync(UserProfile profile, CancellationToken ct) =>
        LockedWriteAsync(Path.Combine(root, "profile.json"), JsonSerializer.SerializeToUtf8Bytes(profile, Options), ct);

    public async Task<ProjectBinding?> LoadBindingAsync(string repoPath, CancellationToken ct) =>
        (await LoadBindingsAsync(ct)).GetValueOrDefault(Path.GetFullPath(repoPath));

    public async Task<IReadOnlyList<ProjectBinding>> ListBindingsAsync(CancellationToken ct) =>
        [.. (await LoadBindingsAsync(ct)).OrderBy(b => b.Key, PathComparer).Select(b => b.Value)];

    public async Task SaveBindingAsync(ProjectBinding binding, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var bindings = await LoadBindingsAsync(ct);
            bindings[Path.GetFullPath(binding.RepoPath)] = binding;
            await WriteAsync(Path.Combine(root, "projects.json"), JsonSerializer.SerializeToUtf8Bytes(bindings, Options), ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<ConfigState?> LoadSnapshotAsync(string repoPath, string environment, CancellationToken ct) =>
        ReadAsync<ConfigState>(SnapshotPath(repoPath, environment), ct);

    public Task SaveSnapshotAsync(string repoPath, string environment, ConfigState state, CancellationToken ct) =>
        LockedWriteAsync(SnapshotPath(repoPath, environment), JsonSerializer.SerializeToUtf8Bytes(state, Options), ct);

    public Task DeleteSnapshotsAsync(string repoPath, CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(SnapshotPath(repoPath, "x"))!;
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }

        return Task.CompletedTask;
    }

    public async Task<byte[]> GetOrCreateFingerprintKeyAsync(CancellationToken ct)
    {
        var path = Path.Combine(root, "fingerprint.key");
        if (File.Exists(path))
        {
            return await File.ReadAllBytesAsync(path, ct);
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (File.Exists(path))
            {
                return await File.ReadAllBytesAsync(path, ct);
            }

            var key = RandomNumberGenerator.GetBytes(32);
            await WriteAsync(path, key, ct);
            return key;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task LockedWriteAsync(string path, byte[] content, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await WriteAsync(path, content, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Dictionary<string, ProjectBinding>> LoadBindingsAsync(CancellationToken ct) =>
        new(await ReadAsync<Dictionary<string, ProjectBinding>>(Path.Combine(root, "projects.json"), ct) ?? [], PathComparer);

    private string SnapshotPath(string repoPath, string environment)
    {
        var fullPath = Path.GetFullPath(repoPath);
        var key = OperatingSystem.IsWindows() ? fullPath.ToUpperInvariant() : fullPath;
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(root, "snapshots", hash, environment + ".json");
    }

    private static async Task<T?> ReadAsync<T>(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
        {
            return default;
        }

        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<T>(stream, Options, ct);
    }

    /// <summary>Owner-only on Linux and macOS (<see cref="PrivateFile"/>): the fingerprint key and the snapshots are not for other users.</summary>
    private static Task WriteAsync(string path, byte[] content, CancellationToken ct) => PrivateFile.ReplaceAsync(path, content, ct);
}
