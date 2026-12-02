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
    public async Task A_mention_in_a_referenced_project_counts()
    {
        Write("Orders/Orders.csproj", """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <ItemGroup>
                <ProjectReference Include="..\Shared\ServiceDefaults\ServiceDefaults.csproj" />
              </ItemGroup>
            </Project>
            """);
        Write("Orders/Program.cs", "builder.AddServiceDefaults();");
        Write("Shared/ServiceDefaults/ServiceDefaults.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("Shared/ServiceDefaults/Extensions.cs", "builder.Configuration.AddJsonFile(\"appsettings.local.json\", optional: true);");

        Assert.True(await _probe.ReferencesFileAsync(Project(), "appsettings.local.json", CancellationToken.None));
    }

    [Fact]
    public async Task Project_references_are_followed_transitively_and_cycles_end()
    {
        Write("Orders/Orders.csproj", "<Project><ItemGroup><ProjectReference Include=\"../A/A.csproj\" /></ItemGroup></Project>");
        Write("A/A.csproj", "<Project><ItemGroup><ProjectReference Include=\"../B/B.csproj\" /><ProjectReference Include=\"../Orders/Orders.csproj\" /></ItemGroup></Project>");
        Write("B/B.csproj", "<Project><ItemGroup><ProjectReference Include=\"../A/A.csproj\" /><ProjectReference Include=\"../Missing/Missing.csproj\" /></ItemGroup></Project>");
        Write("B/Config.cs", "\"appsettings.local.json\"");

        Assert.True(await _probe.ReferencesFileAsync(Project(), "appsettings.local.json", CancellationToken.None));
    }

    [Fact]
    public async Task Unrelated_project_mentions_do_not_count()
    {
        Write("Orders/Orders.csproj", "<Project />");
        Write("Billing/Billing.csproj", "<Project />");
        Write("Billing/Program.cs", "\"appsettings.local.json\"");

        Assert.False(await _probe.ReferencesFileAsync(Project(), "appsettings.local.json", CancellationToken.None));
    }

    [Fact]
    public async Task A_name_built_at_runtime_from_the_stem_counts()
    {
        Write("Orders/Orders.csproj", "<Project />");
        Write("Orders/Program.cs", "builder.Configuration.AddJsonFile($\"appsettings.local.{extension}\", optional: true);");

        Assert.True(await _probe.ReferencesFileAsync(Project(), "appsettings.local.json", CancellationToken.None));
    }

    [Fact]
    public async Task An_unreadable_csproj_still_searches_the_project_folder()
    {
        Write("Orders/Orders.csproj", "<Project");
        Write("Orders/Program.cs", "\"appsettings.local.json\"");

        Assert.True(await _probe.ReferencesFileAsync(Project(), "appsettings.local.json", CancellationToken.None));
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
