using AzCfg.Core.Model;

namespace AzCfg.Core.Tests.Model;

public class LocalTargetBindingTests
{
    [Theory]
    [InlineData(LocalTargetKind.UserSecrets, LocalFileFormat.NestedJson)]
    [InlineData(LocalTargetKind.AppSettingsLocal, LocalFileFormat.NestedJson)]
    [InlineData(LocalTargetKind.LocalSettings, LocalFileFormat.FlatDictionary)]
    public void Constructor_ValidCombination_Succeeds(LocalTargetKind kind, LocalFileFormat format)
    {
        var binding = new LocalTargetBinding(kind, "src/Service/Service.csproj", format);

        Assert.Equal(kind, binding.Kind);
        Assert.Equal(format, binding.Format);
        Assert.Equal("src/Service/Service.csproj", binding.ProjectPath);
    }

    [Fact]
    public void Constructor_LocalSettingsWithNestedJson_Throws()
    {
        Assert.Throws<ArgumentException>(
            () => new LocalTargetBinding(LocalTargetKind.LocalSettings, "Service.csproj", LocalFileFormat.NestedJson));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_BlankProjectPath_Throws(string? projectPath)
    {
        Assert.ThrowsAny<ArgumentException>(
            () => new LocalTargetBinding(LocalTargetKind.UserSecrets, projectPath!, LocalFileFormat.NestedJson));
    }

    [Fact]
    public void Constructor_UserSecretsWithFlatDictionary_Succeeds()
    {
        // Allowed by the contract; MVP never produces this combination, but it is not forbidden.
        var binding = new LocalTargetBinding(LocalTargetKind.UserSecrets, "Service.csproj", LocalFileFormat.FlatDictionary);

        Assert.Equal(LocalFileFormat.FlatDictionary, binding.Format);
    }

    [Fact]
    public void Constructor_AppSettingsLocalWithFlatDictionary_Succeeds()
    {
        var binding = new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, "Service.csproj", LocalFileFormat.FlatDictionary);

        Assert.Equal(LocalFileFormat.FlatDictionary, binding.Format);
    }

    // ADR 0017 D1: AppSettings target and FileName.
    [Theory]
    [InlineData(null)]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Development.json")]
    [InlineData("APPSETTINGS.Staging.JSON")]
    public void Constructor_AppSettingsWithAppSettingsFileName_Succeeds(string? fileName)
    {
        var binding = new LocalTargetBinding(LocalTargetKind.AppSettings, "Service.csproj", LocalFileFormat.NestedJson, fileName);

        Assert.Equal(fileName, binding.FileName);
    }

    [Theory]
    [InlineData("appsettings.local.json")]
    [InlineData("appsettings.Local.json")]
    [InlineData("settings.json")]
    [InlineData("appsettings..json")]
    [InlineData("appsettings.json.bak")]
    [InlineData("sub/appsettings.json")]
    [InlineData("sub\appsettings.json")]
    [InlineData("")]
    public void Constructor_AppSettingsWithOtherFileName_Throws(string fileName)
    {
        Assert.Throws<ArgumentException>(
            () => new LocalTargetBinding(LocalTargetKind.AppSettings, "Service.csproj", LocalFileFormat.NestedJson, fileName));
    }

    [Fact]
    public void Constructor_AppSettingsWithFlatDictionary_Throws()
    {
        Assert.Throws<ArgumentException>(
            () => new LocalTargetBinding(LocalTargetKind.AppSettings, "Service.csproj", LocalFileFormat.FlatDictionary));
    }

    [Theory]
    [InlineData("appsettings.mine.json")]
    [InlineData("secrets.local.json")]
    public void Constructor_AppSettingsLocalWithCustomJsonName_Succeeds(string fileName)
    {
        var binding = new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, "Service.csproj", LocalFileFormat.NestedJson, fileName);

        Assert.Equal(fileName, binding.ResolvedFileName);
    }

    [Theory]
    [InlineData("secrets.txt")]
    [InlineData("dir/local.json")]
    [InlineData("appsettings.json")]
    [InlineData(".json")]
    public void Constructor_AppSettingsLocalWithInvalidName_Throws(string fileName)
    {
        Assert.Throws<ArgumentException>(
            () => new LocalTargetBinding(LocalTargetKind.AppSettingsLocal, "Service.csproj", LocalFileFormat.NestedJson, fileName));
    }

    [Theory]
    [InlineData(LocalTargetKind.UserSecrets, LocalFileFormat.NestedJson)]
    [InlineData(LocalTargetKind.LocalSettings, LocalFileFormat.FlatDictionary)]
    public void Constructor_FileNameOnFixedFileKind_Throws(LocalTargetKind kind, LocalFileFormat format)
    {
        Assert.Throws<ArgumentException>(() => new LocalTargetBinding(kind, "Service.csproj", format, "custom.json"));
    }

    [Theory]
    [InlineData(LocalTargetKind.AppSettings, LocalFileFormat.NestedJson, "appsettings.json")]
    [InlineData(LocalTargetKind.AppSettingsLocal, LocalFileFormat.NestedJson, "appsettings.local.json")]
    [InlineData(LocalTargetKind.LocalSettings, LocalFileFormat.FlatDictionary, "local.settings.json")]
    [InlineData(LocalTargetKind.UserSecrets, LocalFileFormat.NestedJson, "secrets.json")]
    public void ResolvedFileName_WithoutFileName_IsKindDefault(LocalTargetKind kind, LocalFileFormat format, string expected)
    {
        Assert.Equal(expected, new LocalTargetBinding(kind, "Service.csproj", format).ResolvedFileName);
    }

    [Fact]
    public void Equality_IncludesFileName()
    {
        var a = new LocalTargetBinding(LocalTargetKind.AppSettings, "Service.csproj", LocalFileFormat.NestedJson);
        var b = new LocalTargetBinding(LocalTargetKind.AppSettings, "Service.csproj", LocalFileFormat.NestedJson, "appsettings.Development.json");

        Assert.NotEqual(a, b);
        Assert.Equal(b, b with { });
    }
}
