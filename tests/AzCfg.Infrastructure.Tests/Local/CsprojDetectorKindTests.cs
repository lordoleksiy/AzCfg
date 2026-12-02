using AzCfg.Core.Model;
using AzCfg.Infrastructure.Local;

namespace AzCfg.Infrastructure.Tests.Local;

/// <summary>ADR 0017 D7: <see cref="ProjectInfo.Kind"/> from fixture <c>.csproj</c> files as the <c>dotnet new</c> templates write them.</summary>
public sealed class CsprojDetectorKindTests : IDisposable
{
    private const string Web = """
        <Project Sdk="Microsoft.NET.Sdk.Web">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
            <UserSecretsId>aspnet-Orders-0b1c</UserSecretsId>
          </PropertyGroup>
        </Project>
        """;

    private const string Worker = """
        <Project Sdk="Microsoft.NET.Sdk.Worker">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
            <UserSecretsId>dotnet-Worker-7f2a</UserSecretsId>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Microsoft.Extensions.Hosting" Version="10.0.0" />
          </ItemGroup>
        </Project>
        """;

    private const string Console = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net10.0</TargetFramework>
          </PropertyGroup>
        </Project>
        """;

    /// <summary>Isolated worker model; newer templates may omit <c>AzureFunctionsVersion</c>, so the package alone decides.</summary>
    private const string FunctionsIsolated = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <OutputType>Exe</OutputType>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
          </PropertyGroup>
          <ItemGroup>
            <FrameworkReference Include="Microsoft.AspNetCore.App" />
            <PackageReference Include="Microsoft.Azure.Functions.Worker" Version="2.0.0" />
            <PackageReference Include="Microsoft.Azure.Functions.Worker.Sdk" Version="2.0.0" />
          </ItemGroup>
          <ItemGroup>
            <None Update="host.json" CopyToOutputDirectory="PreserveNewest" />
            <None Update="local.settings.json" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="Never" />
          </ItemGroup>
        </Project>
        """;

    private const string FunctionsInProcess = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net8.0</TargetFramework>
            <AzureFunctionsVersion>v4</AzureFunctionsVersion>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Microsoft.NET.Sdk.Functions" Version="4.4.0" />
          </ItemGroup>
          <ItemGroup>
            <None Update="host.json" CopyToOutputDirectory="PreserveNewest" />
            <None Update="local.settings.json" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="Never" />
          </ItemGroup>
        </Project>
        """;

    /// <summary>In-process without <c>AzureFunctionsVersion</c>: the <c>Microsoft.NET.Sdk.Functions</c> package alone decides.</summary>
    private const string FunctionsPackageOnly = """
        <Project Sdk="Microsoft.NET.Sdk">
          <ItemGroup>
            <PackageReference Include="microsoft.net.sdk.functions" Version="4.4.0" />
          </ItemGroup>
        </Project>
        """;

    private const string Library = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
          </PropertyGroup>
        </Project>
        """;

    private const string Tests = """
        <Project Sdk="Microsoft.NET.Sdk.Web">
          <PropertyGroup>
            <IsTestProject>true</IsTestProject>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.12.0" />
          </ItemGroup>
        </Project>
        """;

    private readonly string _repo = Path.Combine(Path.GetTempPath(), "azcfg-tests", Guid.NewGuid().ToString("N"));

    public static TheoryData<string, string, ProjectKind> Fixtures => new()
    {
        { "Web", Web, ProjectKind.Web },
        { "Worker", Worker, ProjectKind.Worker },
        { "Console", Console, ProjectKind.Worker },
        { "FunctionsIsolated", FunctionsIsolated, ProjectKind.Functions },
        { "FunctionsInProcess", FunctionsInProcess, ProjectKind.Functions },
        { "FunctionsPackageOnly", FunctionsPackageOnly, ProjectKind.Functions },
        { "Library", Library, ProjectKind.Library },
        { "Tests", Tests, ProjectKind.Library },
    };

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task DetectAsync_SetsKind_AndIsAzureFunctionsFollowsIt(string name, string csproj, ProjectKind expected)
    {
        var path = Path.Combine(_repo, name, name + ".csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, csproj);

        var project = Assert.Single(await new CsprojDetector().DetectAsync(_repo, CancellationToken.None));

        Assert.Equal(expected, project.Kind);
        Assert.Equal(expected == ProjectKind.Functions, project.IsAzureFunctions);
        Assert.Equal(expected == ProjectKind.Library, project.IsLibrary);
    }

    [Fact]
    public async Task DetectAsync_FunctionsSignalsFromDirectoryBuildProps_UpTheFolderTree_AreHonoured()
    {
        Write("Directory.Build.props", "<Project><PropertyGroup><AzureFunctionsVersion>v4</AzureFunctionsVersion></PropertyGroup></Project>");
        Write("src/Functions/Functions.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>");
        Write("other/Directory.Build.props", "<Project><ItemGroup><PackageReference Include=\"Microsoft.Azure.Functions.Worker.Sdk\" /></ItemGroup></Project>");

        var functions = Assert.Single(await new CsprojDetector().DetectAsync(_repo, CancellationToken.None));

        Assert.Equal(ProjectKind.Functions, functions.Kind);
        Assert.True(functions.IsAzureFunctions);
    }

    [Fact]
    public async Task DetectAsync_FunctionsPackageInNearestDirectoryBuildProps_AndSiblingPropsDoNotApply()
    {
        Write("src/Directory.Build.props", "<Project><ItemGroup><PackageReference Include=\"Microsoft.Azure.Functions.Worker.Sdk\" /></ItemGroup></Project>");
        Write("src/Functions/Functions.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>");
        Write("tools/Directory.Build.props", "<Project");
        Write("tools/Cli/Cli.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>");

        var projects = (await new CsprojDetector().DetectAsync(_repo, CancellationToken.None)).ToDictionary(p => p.Name);

        Assert.Equal(ProjectKind.Functions, projects["Functions"].Kind);
        Assert.Equal(ProjectKind.Worker, projects["Cli"].Kind);
    }

    private void Write(string relative, string content)
    {
        var path = Path.Combine(_repo, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    public void Dispose()
    {
        if (Directory.Exists(_repo))
        {
            Directory.Delete(_repo, recursive: true);
        }
    }
}
