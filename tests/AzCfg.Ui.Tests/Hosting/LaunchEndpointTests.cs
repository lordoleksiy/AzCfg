using System.Net;
using System.Net.Http.Json;
using AzCfg.Ui.Application.Launch;
using AzCfg.Ui.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace AzCfg.Ui.Tests.Hosting;

/// <summary>1.4.1 single instance: a second <c>azcfg ui</c> hands its path to the running host over loopback, with its login token.</summary>
public sealed class LaunchEndpointTests : IDisposable
{
    private readonly WebApplicationFactory<Program> _factory = new();

    public void Dispose() => _factory.Dispose();

    private string Token => _factory.Services.GetRequiredService<AccessToken>().Value;

    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static HttpRequestMessage Launch(string? token, string path) =>
        new(HttpMethod.Post, "/api/launch")
        {
            Content = JsonContent.Create(new { path, isDefault = false }),
            Headers = { { RunningHost.TokenHeader, token ?? string.Empty } },
        };

    [Fact]
    public async Task Launch_WithTheToken_QueuesTheRequestAndReturnsALoginUrl()
    {
        var folder = Path.GetTempPath();

        var response = await Client().SendAsync(Launch(Token, folder));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var url = (await response.Content.ReadFromJsonAsync<LaunchReply>())!.Url;
        Assert.Contains($"/login?t={Token}&launch=", url, StringComparison.Ordinal);
        var id = url[(url.IndexOf("&launch=", StringComparison.Ordinal) + 8)..];
        Assert.Equal(new LaunchRequest(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))), _factory.Services.GetRequiredService<LaunchRequests>().Take(id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong")]
    public async Task Launch_WithoutTheToken_Is401(string? token)
    {
        var response = await Client().SendAsync(Launch(token, Path.GetTempPath()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_WithALaunchId_RedirectsToTheWorkbenchWithIt()
    {
        var response = await Client().GetAsync($"/login?t={Token}&launch=AbC_-12");

        Assert.Equal("/?launch=AbC_-12", response.Headers.Location?.OriginalString);
    }

    [Theory]
    [InlineData("a%2Fb")]
    [InlineData("%3Cscript%3E")]
    public async Task Login_WithAMalformedLaunchId_RedirectsToTheRoot(string launch)
    {
        var response = await Client().GetAsync($"/login?t={Token}&launch={launch}");

        Assert.Equal("/", response.Headers.Location?.OriginalString);
    }

    private sealed record LaunchReply(string Url);
}
