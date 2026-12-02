using AzCfg.Core.Model;

namespace AzCfg.Core.Tests.Model;

public class LocalPatchTests
{
    [Fact]
    public void ToString_NeverPrintsAValue()
    {
        const string canary = "canary-7f3c-value";
        var patch = new LocalPatch([new LocalValue("Orders:Url", canary)], ["Orders:Old"]);

        Assert.DoesNotContain(canary, patch.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(canary, string.Join(",", patch.Set), StringComparison.Ordinal);
    }

    [Fact]
    public void PatchCheck_Blocked_CarriesReason()
    {
        var check = PatchCheck.Blocked("comment inside an array");

        Assert.False(check.CanPatch);
        Assert.Equal("comment inside an array", check.Reason);
        Assert.True(PatchCheck.Ok.CanPatch);
    }
}
