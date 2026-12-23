using System.Diagnostics;
using AzCfg.Ui.Hosting;

namespace AzCfg.Ui.Tests.Hosting;

/// <summary>1.4.1: the running host's file in the state root and the hand-off of a second <c>azcfg ui</c>.</summary>
public sealed class RunningHostTests : IDisposable
{
    private readonly string _state = Path.Combine(Path.GetTempPath(), $"azcfg-host-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_state))
        {
            Directory.Delete(_state, true);
        }
    }

    private UiHostOptions Options(string? demo = null) => new() { StateRoot = _state, Open = _state, Demo = demo };

    [Fact]
    public void Write_OnUnix_IsOwnerOnly_AlsoWhenTheFileExisted()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var file = RunningHost.FilePath(_state);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "old");
        File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        RunningHost.Write(_state, new RunningHostInfo(Environment.ProcessId, "http://127.0.0.1:5199", "tok"));

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file)!, "*.tmp"));
    }

    [Fact]
    public void Write_Read_Delete_RoundTrip()
    {
        RunningHost.Write(_state, new RunningHostInfo(Environment.ProcessId, "http://127.0.0.1:5199", "tok"));

        Assert.Equal(new RunningHostInfo(Environment.ProcessId, "http://127.0.0.1:5199", "tok"), RunningHost.Read(_state));

        RunningHost.Delete(_state, Environment.ProcessId);
        Assert.Null(RunningHost.Read(_state));
    }

    [Fact]
    public void Delete_OfAnotherProcess_KeepsTheFile()
    {
        RunningHost.Write(_state, new RunningHostInfo(Environment.ProcessId, "http://127.0.0.1:5199", "tok"));

        RunningHost.Delete(_state, Environment.ProcessId + 1);

        Assert.NotNull(RunningHost.Read(_state));
    }

    [Fact]
    public void Read_CorruptFile_IsNull()
    {
        Directory.CreateDirectory(Path.Combine(_state, "ui"));
        File.WriteAllText(RunningHost.FilePath(_state), "{ not json");

        Assert.Null(RunningHost.Read(_state));
    }

    [Fact]
    public async Task HandOff_WithoutAHostFile_IsNull() =>
        Assert.Null(await RunningHost.TryHandOffAsync(Options(), null, CancellationToken.None));

    [Fact]
    public async Task HandOff_OfADeadProcess_IsNull()
    {
        RunningHost.Write(_state, new RunningHostInfo(DeadPid(), "http://127.0.0.1:9", "tok"));

        Assert.Null(await RunningHost.TryHandOffAsync(Options(), new ReplyHandler("{\"url\":\"x\"}"), CancellationToken.None));
    }

    [Fact]
    public async Task HandOff_ToALiveHost_PostsThePathWithTheTokenAndReturnsTheUrl()
    {
        RunningHost.Write(_state, new RunningHostInfo(Environment.ProcessId, "http://127.0.0.1:5199", "tok"));
        var handler = new ReplyHandler("{\"url\":\"http://127.0.0.1:5199/login?t=tok&launch=abc\"}");

        var url = await RunningHost.TryHandOffAsync(Options(), handler, CancellationToken.None);

        Assert.Equal("http://127.0.0.1:5199/login?t=tok&launch=abc", url);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("http://127.0.0.1:5199/api/launch", request.Uri);
        Assert.Equal("tok", request.Token);
        Assert.Contains("isDefault", request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HandOff_CarriesThePlanFileOfReview()
    {
        RunningHost.Write(_state, new RunningHostInfo(Environment.ProcessId, "http://127.0.0.1:5199", "tok"));
        var handler = new ReplyHandler("{\"url\":\"http://127.0.0.1:5199/login?t=tok&launch=abc\"}");
        var plan = Path.Combine(_state, "orders.plan.json");

        await RunningHost.TryHandOffAsync(Options(), handler, CancellationToken.None);
        await RunningHost.TryHandOffAsync(new UiHostOptions { StateRoot = _state, Open = _state, Review = plan }, handler, CancellationToken.None);

        Assert.Contains("\"review\":null", handler.Requests[0].Body, StringComparison.Ordinal);
        Assert.Contains("orders.plan.json", handler.Requests[1].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HandOff_HostNotAnswering_IsNull()
    {
        RunningHost.Write(_state, new RunningHostInfo(Environment.ProcessId, "http://127.0.0.1:5199", "tok"));

        Assert.Null(await RunningHost.TryHandOffAsync(Options(), new ReplyHandler(null), CancellationToken.None));
    }

    [Fact]
    public async Task HandOff_InDemo_NeverReusesAHost()
    {
        RunningHost.Write(_state, new RunningHostInfo(Environment.ProcessId, "http://127.0.0.1:5199", "tok"));
        var handler = new ReplyHandler("{\"url\":\"x\"}");

        Assert.Null(await RunningHost.TryHandOffAsync(Options("full"), handler, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    private static int DeadPid()
    {
        using var process = Process.Start(new ProcessStartInfo("dotnet", "--version") { RedirectStandardOutput = true, UseShellExecute = false })!;
        process.WaitForExit();
        return process.Id;
    }

    private sealed class ReplyHandler(string? json) : HttpMessageHandler
    {
        public List<(string Uri, string? Token, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.ToString(), request.Headers.TryGetValues(RunningHost.TokenHeader, out var v) ? v.Single() : null, await request.Content!.ReadAsStringAsync(cancellationToken)));
            return json is null
                ? throw new HttpRequestException("connection refused")
                : new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        }
    }
}
