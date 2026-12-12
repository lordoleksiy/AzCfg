using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;

namespace AzCfg.Ui.Hosting;

/// <summary>
/// Single instance of <c>azcfg ui</c> (ADR 0016 amendment, 1.4.1). A real (non-demo) host records itself in
/// <c>&lt;state root&gt;/ui/host.json</c> (per-user folder: process id, loopback address, its login token) and removes the file when
/// it stops. A second launch whose host file names a live process posts its path to <c>POST /api/launch</c> with the token in
/// <see cref="TokenHeader"/>; the running host queues the request and answers with a login URL that opens it in a new window. Any
/// failure (no file, dead process, no answer within 3 s, a refusal) means: start a new host. The demo never reuses a host.
/// </summary>
public static class RunningHost
{
    public const string TokenHeader = "X-AzCfg-Token";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static string FilePath(string stateRoot) => Path.Combine(stateRoot, "ui", "host.json");

    public static void Write(string stateRoot, RunningHostInfo info)
    {
        var file = FilePath(stateRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = $"{file}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(info, Json));
        File.Move(temp, file, overwrite: true);
    }

    public static RunningHostInfo? Read(string stateRoot)
    {
        try
        {
            return File.Exists(FilePath(stateRoot)) ? JsonSerializer.Deserialize<RunningHostInfo>(File.ReadAllText(FilePath(stateRoot)), Json) : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Removes the host file when it is still this process's (<paramref name="pid"/>); a newer host's file stays.</summary>
    public static void Delete(string stateRoot, int pid)
    {
        try
        {
            if (Read(stateRoot)?.Pid == pid)
            {
                File.Delete(FilePath(stateRoot));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // best effort: a stale file is detected by the next launch (dead process or no answer)
        }
    }

    /// <summary>The login URL the running host returned for <paramref name="options"/>' path, or <c>null</c> to start a new host.</summary>
    public static async Task<string?> TryHandOffAsync(UiHostOptions options, HttpMessageHandler? handler, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Demo is not null || Read(options.StateRoot) is not { } host || !IsAlive(host.Pid))
        {
            return null;
        }

        try
        {
            using var client = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            client.Timeout = TimeSpan.FromSeconds(3);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{host.Address.TrimEnd('/')}/api/launch")
            {
                Content = JsonContent.Create(new LaunchBody(options.Open, options.OpenIsDefault)),
            };
            request.Headers.Add(TokenHeader, host.Token);
            using var response = await client.SendAsync(request, ct);
            return response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<LaunchReply>(Json, ct) is { Url: { Length: > 0 } url } ? url : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static bool IsAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>The body of <c>POST /api/launch</c>.</summary>
    public sealed record LaunchBody(string? Path, bool IsDefault);

    /// <summary>The answer of <c>POST /api/launch</c>.</summary>
    public sealed record LaunchReply(string Url);
}
