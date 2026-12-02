namespace AzCfg.Ui.Demo;

/// <summary>
/// Writes the sample solution <c>Shop</c>: <c>Shop.slnx</c> with <c>src/Orders.Api</c> (Web SDK, user secrets,
/// <c>appsettings.json</c>), <c>src/Storefront.Web</c> (Web SDK, user secrets, <c>appsettings.json</c> with framework defaults and
/// <c>appsettings.Development.json</c> — bound with its values in <c>appsettings.json</c>, ADR 0017), <c>src/Orders.Functions</c>
/// (Azure Functions, <c>local.settings.json</c>), <c>src/Billing.Worker</c> (Worker SDK) and <c>src/Shop.Contracts</c> (library), plus the loose test
/// project <c>tests/Orders.Tests</c> that is not part of the solution; and the second solution <c>Admin</c>:
/// <c>Admin.slnx</c> with <c>tools/Admin.Cli</c> (console app) and <c>tools/Admin.Core</c> (library).
/// </summary>
public static class SampleWorkspace
{
    public const string OrdersApiUserSecretsId = "9d3b6f0e-4c1a-4f58-9a52-5d1c7e2b8a31";

    public const string StorefrontUserSecretsId = "3f0c2a7e-8b41-4d6a-9e15-c2b7d94a6f08";

    public static string OrdersApiCsproj(string workspace) => Path.Combine(workspace, "src", "Orders.Api", "Orders.Api.csproj");

    public static string StorefrontCsproj(string workspace) => Path.Combine(workspace, "src", "Storefront.Web", "Storefront.Web.csproj");

    public static string FunctionsCsproj(string workspace) => Path.Combine(workspace, "src", "Orders.Functions", "Orders.Functions.csproj");

    public static void Write(string workspace)
    {
        File.WriteAllText(
            Path.Combine(Directory.CreateDirectory(workspace).FullName, "Shop.slnx"),
            """
            <Solution>
              <Project Path="src/Orders.Api/Orders.Api.csproj" />
              <Project Path="src/Billing.Worker/Billing.Worker.csproj" />
              <Project Path="src/Shop.Contracts/Shop.Contracts.csproj" />
              <Project Path="src/Orders.Functions/Orders.Functions.csproj" />
              <Project Path="src/Storefront.Web/Storefront.Web.csproj" />
            </Solution>

            """);
        WriteProject(workspace, "src/Orders.Api", "Orders.Api", "Microsoft.NET.Sdk.Web", $"<UserSecretsId>{OrdersApiUserSecretsId}</UserSecretsId>", """
            <ProjectReference Include="..\Shop.Contracts\Shop.Contracts.csproj" />
            """, withAppSettings: true);
        WriteProject(workspace, "src/Billing.Worker", "Billing.Worker", "Microsoft.NET.Sdk.Worker", "", "", withAppSettings: true);
        WriteProject(workspace, "src/Shop.Contracts", "Shop.Contracts", "Microsoft.NET.Sdk", "", "", withAppSettings: false);
        WriteProject(workspace, "src/Orders.Functions", "Orders.Functions", "Microsoft.NET.Sdk", "<AzureFunctionsVersion>v4</AzureFunctionsVersion>", "", withAppSettings: false);
        WriteFunctionsSettings(workspace, "src/Orders.Functions");
        WriteProject(workspace, "src/Storefront.Web", "Storefront.Web", "Microsoft.NET.Sdk.Web", $"<UserSecretsId>{StorefrontUserSecretsId}</UserSecretsId>", "", withAppSettings: true);
        File.WriteAllText(
            Path.Combine(workspace, "src", "Storefront.Web", "appsettings.Development.json"),
            """
            {
              "Logging": { "LogLevel": { "Default": "Debug" } },
              "Storefront": { "PageSize": "12" }
            }

            """);
        WriteProject(workspace, "tests/Orders.Tests", "Orders.Tests", "Microsoft.NET.Sdk", "<IsTestProject>true</IsTestProject>", """
            <ProjectReference Include="..\..\src\Orders.Api\Orders.Api.csproj" />
            """, withAppSettings: false);
        WriteAdminSolution(workspace);
    }

    /// <summary>The second solution <c>Admin</c> (so the explorer filter has something to narrow): a console app and its library.</summary>
    private static void WriteAdminSolution(string workspace)
    {
        File.WriteAllText(
            Path.Combine(workspace, "Admin.slnx"),
            """
            <Solution>
              <Project Path="tools/Admin.Cli/Admin.Cli.csproj" />
              <Project Path="tools/Admin.Core/Admin.Core.csproj" />
            </Solution>

            """);
        WriteProject(workspace, "tools/Admin.Cli", "Admin.Cli", "Microsoft.NET.Sdk", "<OutputType>Exe</OutputType>", """
            <ProjectReference Include="..\Admin.Core\Admin.Core.csproj" />
            """, withAppSettings: true);
        WriteProject(workspace, "tools/Admin.Core", "Admin.Core", "Microsoft.NET.Sdk", "", "", withAppSettings: false);
    }

    private static void WriteFunctionsSettings(string workspace, string folder)
    {
        var directory = Path.Combine(workspace, folder);
        File.WriteAllText(
            Path.Combine(directory, "host.json"),
            """
            {
              "version": "2.0"
            }

            """);
        File.WriteAllText(
            Path.Combine(directory, "local.settings.json"),
            """
            {
              "IsEncrypted": false,
              "Values": {
                "AzureWebJobsStorage": "UseDevelopmentStorage=true",
                "FUNCTIONS_WORKER_RUNTIME": "dotnet-isolated",
                "Orders:ProcessingDelaySeconds": "5"
              },
              "Host": {
                "CORS": "*"
              }
            }

            """);
    }

    private static void WriteProject(string workspace, string folder, string name, string sdk, string properties, string items, bool withAppSettings)
    {
        var directory = Directory.CreateDirectory(Path.Combine(workspace, folder)).FullName;
        File.WriteAllText(
            Path.Combine(directory, $"{name}.csproj"),
            $"""
            <Project Sdk="{sdk}">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                {properties}
              </PropertyGroup>
              <ItemGroup>
                {items}
              </ItemGroup>
            </Project>

            """);
        if (withAppSettings)
        {
            File.WriteAllText(
                Path.Combine(directory, "appsettings.json"),
                """
                {
                  "Logging": { "LogLevel": { "Default": "Information" } },
                  "AllowedHosts": "*"
                }

                """);
        }
    }
}
