using AzCfg.Ui.Application.Launch;

namespace AzCfg.Ui.Tests.Application.Launch;

public sealed class LaunchRequestsTests
{
    [Fact]
    public void Take_ReturnsTheRequestOnce()
    {
        var requests = new LaunchRequests();
        var id = requests.Add(new LaunchRequest("/repo"));

        Assert.Equal(new LaunchRequest("/repo"), requests.Take(id));
        Assert.Null(requests.Take(id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown")]
    public void Take_UnknownId_IsNull(string? id) => Assert.Null(new LaunchRequests().Take(id));

    [Fact]
    public void Ids_AreUnguessableAndUrlSafe()
    {
        var requests = new LaunchRequests();
        var a = requests.Add(new LaunchRequest(null));
        var b = requests.Add(new LaunchRequest(null));

        Assert.NotEqual(a, b);
        Assert.True(a.Length >= 22);
        Assert.Matches("^[A-Za-z0-9_-]+$", a);
    }

    [Fact]
    public void OnlyTheNewestRequestsAreKept()
    {
        var requests = new LaunchRequests();
        var first = requests.Add(new LaunchRequest("/first"));
        for (var i = 0; i < LaunchRequests.Capacity; i++)
        {
            requests.Add(new LaunchRequest($"/r{i}"));
        }

        Assert.Null(requests.Take(first));
    }
}
