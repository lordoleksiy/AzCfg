using AzCfg.Core.Model;
using AzCfg.Core.Security;

namespace AzCfg.Core.Tests.Security;

public class LocalSecrecyTests
{
    private static readonly LocalTargetBinding Local = new(LocalTargetKind.AppSettingsLocal, "/repo/src/Api", LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Secrets = new(LocalTargetKind.UserSecrets, "/repo/src/Api", LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Functions = new(LocalTargetKind.LocalSettings, "/repo/src/Fn", LocalFileFormat.FlatDictionary);

    private static ProjectBinding Binding(LocalTargetBinding values, LocalTargetBinding secrets) =>
        new("/repo", "orders", values, secrets, new Dictionary<string, Uri>());

    [Fact]
    public void IsMasked_SeparateSecretsTarget_MasksEveryKey() =>
        Assert.True(LocalSecrecy.IsMasked("Feature:Enabled", Secrets, Binding(Local, Secrets)));

    [Fact]
    public void IsMasked_SeparateValuesTarget_MasksNothing() =>
        Assert.False(LocalSecrecy.IsMasked("Db:Password", Local, Binding(Local, Secrets)));

    [Theory]
    [InlineData("Db:Password", true)]
    [InlineData("ConnectionStrings:Main", true)]
    [InlineData("Feature:Enabled", false)]
    public void IsMasked_SharedTarget_MasksSecretLikeKeysOnly(string key, bool masked) =>
        Assert.Equal(masked, LocalSecrecy.IsMasked(key, Functions, Binding(Functions, Functions)));

    [Fact]
    public void IsMasked_NoSourceOrUnboundSource_IsFalse()
    {
        var binding = Binding(Local, Secrets);

        Assert.False(LocalSecrecy.IsMasked("Db:Password", null, binding));
        Assert.False(LocalSecrecy.IsMasked("Db:Password", Functions, binding));
    }

    [Fact]
    public void IsMaskedInText_UserSecretsFile_MasksEveryKeyWhateverItsRole()
    {
        Assert.True(LocalSecrecy.IsMaskedInText("Feature:Enabled", Secrets, Binding(Local, Secrets)));
        Assert.True(LocalSecrecy.IsMaskedInText("Feature:Enabled", Secrets, Binding(Local, Local)));
    }

    [Theory]
    [InlineData("Db:Password", true)]
    [InlineData("Feature:Enabled", false)]
    public void IsMaskedInText_SharedLocalSettings_MasksSecretLikeKeysOnly(string key, bool masked) =>
        Assert.Equal(masked, LocalSecrecy.IsMaskedInText(key, Functions, Binding(Functions, Functions)));

    [Fact]
    public void IsMaskedInText_ValuesTargetOrIncludedFile_MasksNothing()
    {
        var included = new LocalTargetBinding(LocalTargetKind.AppSettings, "/repo/src/Api", LocalFileFormat.NestedJson);

        Assert.False(LocalSecrecy.IsMaskedInText("Db:Password", Local, Binding(Local, Secrets)));
        Assert.False(LocalSecrecy.IsMaskedInText("Db:Password", included, Binding(Local, Secrets)));
    }
}
