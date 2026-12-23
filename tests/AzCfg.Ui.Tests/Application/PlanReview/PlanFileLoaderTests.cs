using AzCfg.Core.Plans;
using AzCfg.Infrastructure.InMemory;
using AzCfg.Ui.Application.PlanReview;
using static AzCfg.Ui.Tests.Application.PlanReview.PlanFixtures;

namespace AzCfg.Ui.Tests.Application.PlanReview;

public sealed class PlanFileLoaderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("azcfg-plan-").FullName;
    private readonly InMemoryUserStateStore _state = new();
    private string? _read;
    private Exception? _readFails;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private PlanFileLoader Loader() => new(_state, text =>
    {
        _read = text;
        return _readFails is { } e ? throw e : File();
    });

    private string Write(string content = "{}")
    {
        var path = Path.Combine(_dir, "plan.json");
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    private async Task BindAsync(string repo, string service = "orders") =>
        await _state.SaveBindingAsync(Binding(repo) with { Service = service }, CancellationToken.None);

    [Fact]
    public async Task Load_ReadsTheFileAndFindsTheBindingByService()
    {
        await BindAsync("C:/src/Orders");
        await BindAsync("C:/src/Billing", "billing");

        var load = await Loader().LoadAsync(Write("the file text"), null, CancellationToken.None);

        Assert.Null(load.Error);
        Assert.Equal("the file text", _read);
        Assert.Equal("C:/src/Orders", load.Binding!.RepoPath);
        Assert.Equal("orders", load.File!.Service);
    }

    [Fact]
    public async Task Load_SeveralProjectsOfTheService_PrefersTheOneUnderTheLaunchPath()
    {
        await BindAsync("C:/src/Alpha");
        await BindAsync("C:/src/Beta");

        var preferred = await Loader().LoadAsync(Write(), "C:/src/Beta", CancellationToken.None);
        var inside = await Loader().LoadAsync(Write(), "C:/src/Beta/Api/Controllers", CancellationToken.None);
        var none = await Loader().LoadAsync(Write(), "C:/elsewhere", CancellationToken.None);

        Assert.Equal("C:/src/Beta", preferred.Binding!.RepoPath);
        Assert.Equal("C:/src/Beta", inside.Binding!.RepoPath);
        Assert.Equal("C:/src/Alpha", none.Binding!.RepoPath);
    }

    [Fact]
    public async Task Load_NoProjectForTheService_IsAnErrorWithoutAFile()
    {
        await BindAsync("C:/src/Billing", "billing");

        var load = await Loader().LoadAsync(Write(), null, CancellationToken.None);

        Assert.Null(load.File);
        Assert.Contains("No project is bound to the service", load.Error);
    }

    [Theory]
    [InlineData("plan.json")]
    [InlineData(@"\\server\share\plan.json")]
    [InlineData("")]
    public async Task Load_ARelativeOrNetworkPath_IsRefused(string path)
    {
        var load = await Loader().LoadAsync(path, null, CancellationToken.None);

        Assert.Contains("full local path", load.Error);
        Assert.Null(_read);
    }

    [Fact]
    public async Task Load_MissingFile_NamesTheFileOnly()
    {
        var load = await Loader().LoadAsync(Path.Combine(_dir, "nope.json"), null, CancellationToken.None);

        Assert.Equal("The plan file nope.json does not exist.", load.Error);
    }

    [Fact]
    public async Task Load_ATooLargeFile_IsNotRead()
    {
        var path = Write(new string('x', PlanFileLoader.MaxBytes + 1));

        var load = await Loader().LoadAsync(path, null, CancellationToken.None);

        Assert.Contains("larger than", load.Error);
        Assert.Null(_read);
    }

    [Fact]
    public async Task Load_AMalformedFile_ShowsTheReadersMessage_NoValue()
    {
        _readFails = new PlanFileException("Unknown property 'changes[0].color'.");

        var load = await Loader().LoadAsync(Write(Sentinel), null, CancellationToken.None);

        Assert.Equal("This is not a usable plan file: Unknown property 'changes[0].color'.", load.Error);
        Assert.DoesNotContain(Sentinel, load.Error);
    }

    [Fact]
    public async Task Load_AnUnexpectedReaderFailure_GivesAGenericMessage()
    {
        _readFails = new InvalidOperationException($"boom {Sentinel}");

        var load = await Loader().LoadAsync(Write(), null, CancellationToken.None);

        Assert.Equal("This is not a usable plan file.", load.Error);
    }
}
