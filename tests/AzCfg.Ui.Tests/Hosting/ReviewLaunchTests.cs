using System.Net;
using System.Net.Http.Json;
using AzCfg.Ui.Application.Launch;
using AzCfg.Ui.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Tests.Hosting;

/// <summary>ADR 0024 D7: <c>azcfg ui --review FILE</c> reaches a fresh host (first launch) and a running one (<c>/api/launch</c>) the same way.</summary>
public sealed class ReviewLaunchTests : IDisposable
{
    private static readonly string Plan = Path.Combine(Path.GetTempPath(), "orders.plan.json");

    private readonly WebApplicationFactory<Program> _factory = new();

    public void Dispose() => _factory.Dispose();

    private string Token => _factory.Services.GetRequiredService<AccessToken>().Value;

    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static HttpRequestMessage Launch(string? token, string? path, string? review) =>
        new(HttpMethod.Post, "/api/launch")
        {
            Content = JsonContent.Create(new { path, isDefault = false, review }),
            Headers = { { RunningHost.TokenHeader, token ?? string.Empty } },
        };

    private LaunchRequest? Queued(HttpResponseMessage response)
    {
        var url = response.Content.ReadFromJsonAsync<Reply>().GetAwaiter().GetResult()!.Url;
        return _factory.Services.GetRequiredService<LaunchRequests>().Take(url[(url.IndexOf("&launch=", StringComparison.Ordinal) + 8)..]);
    }

    [Fact]
    public async Task RunningHost_AFolderAndAPlanFile_AreQueuedTogether()
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));

        var response = await Client().SendAsync(Launch(Token, folder, Plan));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new LaunchRequest(folder, Review: Plan), Queued(response));
    }

    [Fact]
    public async Task RunningHost_OnlyAPlanFile_IsEnough()
    {
        var response = await Client().SendAsync(Launch(Token, null, Plan));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new LaunchRequest(null, Review: Plan), Queued(response));
    }

    [Theory]
    [InlineData("plan.json")]
    [InlineData(@"\\server\share\plan.json")]
    [InlineData("../plan.json")]
    public async Task RunningHost_ARelativeOrNetworkPlanPath_IsRefused(string review)
    {
        var response = await Client().SendAsync(Launch(Token, null, review));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong")]
    public async Task RunningHost_APlanFileWithoutTheToken_Is401_AndQueuesNothing(string? token)
    {
        var response = await Client().SendAsync(Launch(token, null, Plan));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task RunningHost_NeitherPathNorPlan_Is401()
    {
        var response = await Client().SendAsync(Launch(Token, null, null));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public void FreshHost_OpensTheFolderAndThePlanFile()
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));

        var launch = HostSecurityExtensions.InitialLaunch(new UiHostOptions { Open = folder, Review = Plan });

        Assert.Equal(new LaunchRequest(folder, Review: Plan), launch);
    }

    [Fact]
    public void FreshHost_WithoutAPlanFile_IsAsBefore()
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));

        Assert.Equal(new LaunchRequest(folder), HostSecurityExtensions.InitialLaunch(new UiHostOptions { Open = folder }));
        Assert.Null(HostSecurityExtensions.InitialLaunch(new UiHostOptions()));
    }

    [Fact]
    public void Demo_OpensNoFolder_ButThePlanFile()
    {
        Assert.Equal(new LaunchRequest(null, Review: Plan), HostSecurityExtensions.InitialLaunch(new UiHostOptions { Demo = "full", Open = "C:/ignored", Review = Plan }));
        Assert.Null(HostSecurityExtensions.InitialLaunch(new UiHostOptions { Demo = "full", Open = "C:/ignored" }));
    }

    [Fact]
    public void FreshHost_ARelativePlanPath_OpensNoPlan()
    {
        Assert.Null(HostSecurityExtensions.InitialLaunch(new UiHostOptions { Review = "plan.json" }));
    }

    [Fact]
    public void ToArgs_CarriesTheReviewPath()
    {
        var args = UiHost.ToArgs(new UiHostOptions { Review = Plan, StateRoot = "x" });

        Assert.Contains($"--review={Plan}", args);
        Assert.DoesNotContain(UiHost.ToArgs(new UiHostOptions { StateRoot = "x" }), a => a.StartsWith("--review", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_ARelativePlanPath_IsRefusedBeforeAnythingStarts()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => UiHost.RunAsync(new UiHostOptions { Review = "plan.json", NoBrowser = true }, CancellationToken.None));
    }

    private sealed record Reply(string Url);
}
