using AzCfg.Core.Security;

namespace AzCfg.Core.Tests.Security;

public class SecretLikeKeyTests
{
    [Theory]
    [InlineData("Db:Password")]
    [InlineData("Stripe:ApiKey")]
    [InlineData("Auth:ClientSecret")]
    [InlineData("Github:TOKEN")]
    [InlineData("Storage:ConnectionString")]
    [InlineData("ConnectionStrings:Orders")]
    [InlineData("Secrets:0:Value")]
    [InlineData("ApiKeys:Maps")]
    public void IsSecretLike_SecretNamesOrSections_True(string key)
    {
        Assert.True(SecretLikeKey.IsSecretLike(key));
    }

    [Theory]
    [InlineData("Logging:LogLevel:Default")]
    [InlineData("AllowedHosts")]
    [InlineData("Orders:PageSize")]
    [InlineData("Features:0")]
    [InlineData("0")]
    public void IsSecretLike_OrdinarySettings_False(string key)
    {
        Assert.False(SecretLikeKey.IsSecretLike(key));
    }
}
