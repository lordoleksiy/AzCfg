using AzCfg.Core.Model;
using AzCfg.Core.Remotes;

namespace AzCfg.Core.Tests.Remotes;

public sealed class ConfigEnvironmentRemoteTests
{
    private static readonly ConfigEnvironment Dev = new("dev", new Uri("https://store.azconfig.io"), null, false);

    [Fact]
    public void DisplayName_without_remote_is_the_environment_name()
    {
        Assert.Equal("dev", Dev.DisplayName);
    }

    [Fact]
    public void DisplayName_with_remote_is_env_at_remote()
    {
        var env = Dev with { Remote = new BoundRemote("app", new RemoteLocation(RemoteKind.AppServiceSettings, "/subscriptions/s/resourceGroups/rg/providers/Microsoft.Web/sites/app")) };

        Assert.Equal("dev@app", env.DisplayName);
    }
}
