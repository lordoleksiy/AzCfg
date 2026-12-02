using AzCfg.Core.Model;
using AzCfg.Infrastructure.Local;

namespace AzCfg.Infrastructure.Tests.Local;

public sealed class ProjectSourceProbeTests : IDisposable
{
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "azcfg-tests", Guid.NewGuid().ToString("N"));
    private readonly ProjectSourceProbe _probe = new();

    private ProjectInfo Project(string csproj = "Orders/Orders.csproj") => new(_repo, Path.Combine(_repo, csproj), "Orders", false, null);

    private void Write(string relative, string content)
    {
        var path = Path.Combine(_repo, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact]
    public async Task A_cs_file_that_mentions_the_file_name_case_insensitively_is_a_reference()
    {
        Write("Orders/Orders.csproj", "<Project />");
        Write("Orders/Startup/Config.cs", "builder.Configuration.AddJsonFile(\"AppSettings.Local.json\", optional: true);");

        Assert.True(await _probe.ReferencesFileAsync(Project(), "appsettings.local.json", CancellationToken.None));
    }

    [Fact]
    public async Task No_mention_is_not_a_reference()
    {
        Write("Orders/Program.cs", "var app = WebApplication.CreateBuilder(args).Build();");
        Write("Orders/appsettings.local.json", "{}");
        Write("Orders/Notes.txt", "appsettings.local.json");

        Assert.False(await _probe.ReferencesFileAsync(Project(), "appsettings.local.json", CancellationToken.None));
    }

    [Theory]
    [InlineData("bin/Debug/Generated.cs")]
    [InlineData("obj/Generated.cs")]
    [InlineData(".hidden/Generated.cs")]
    public async Task Bin_obj_and_dot_folders_are_skipped(string file)
    {
        Write("Orders/" + file, "\"appsettings.local.json\"");

        Assert.False(await _probe.ReferencesFileAsync(Project(), "appsettings.local.json", CancellationToken.None));
    }

    [Fact]
    public async Task Missing_project_folder_is_not_a_reference()
    {
        Assert.False(await _probe.ReferencesFileAsync(Project("Gone/Gone.csproj"), "appsettings.local.json", CancellationToken.None));
    }

    [Fact]
    public async Task Relative_csproj_path_resolves_against_the_repository()
    {
        Write("Orders/Program.cs", "\"appsettings.local.json\"");

        Assert.True(await _probe.ReferencesFileAsync(new(_repo, "Orders/Orders.csproj", "Orders", false, null), "appsettings.local.json", CancellationToken.None));
    }

    [Fact]
    public async Task Cancelled_token_throws()
    {
        Write("Orders/Program.cs", "x");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _probe.ReferencesFileAsync(Project(), "appsettings.local.json", cts.Token));
    }

    public void Dispose()
    {
        if (Directory.Exists(_repo))
        {
            Directory.Delete(_repo, recursive: true);
        }
    }
}
