using System.Text;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Infrastructure.Local;
using Microsoft.Extensions.Configuration.UserSecrets;

namespace AzCfg.Infrastructure.Tests.Local;

/// <summary>ADR 0019 D1-D3: every JSON local target is patched in place, keeps everything it was not told to change, and is guarded by the file stamp.</summary>
public sealed class PatchableJsonTargetsTests : IDisposable
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private readonly string _root = Directory.CreateTempSubdirectory("azcfg-patchable-tests-").FullName;
    private readonly string _secretsId = $"azcfg-tests-{Guid.NewGuid():N}";

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        var secrets = Path.GetDirectoryName(PathHelper.GetSecretsPathFromSecretsId(_secretsId))!;
        if (Directory.Exists(secrets))
        {
            Directory.Delete(secrets, recursive: true);
        }
    }

    [Fact]
    public async Task AppSettingsLocal_Patch_KeepsBomCommentsOrderTrailingCommasAndKeyForms()
    {
        var path = Path.Combine(_root, "appsettings.local.json");
        const string original = "{\n  // mine\n  \"Zeta\": 1,\n  \"Api\": {\n    \"Url\": \"old\", // keep\n    \"Retries\": 3,\n  },\n  \"Flat:Key\": \"a\",\n}\n";
        await File.WriteAllBytesAsync(path, [.. Bom, .. Encoding.UTF8.GetBytes(original)]);

        await new AppSettingsLocalTarget().PatchAsync(AppSettingsLocal(), new LocalPatch(
            [new("Api:Url", "new"), new("Flat:Key", "b"), new("Api:Extra", "x"), new("Other:Leaf", "y")], []), default);

        var bytes = await File.ReadAllBytesAsync(path);
        Assert.True(bytes.AsSpan().StartsWith(Bom));
        Assert.Equal(
            "{\n  // mine\n  \"Zeta\": 1,\n  \"Api\": {\n    \"Url\": \"new\", // keep\n    \"Retries\": 3,\n    \"Extra\": \"x\",\n  },\n  \"Flat:Key\": \"b\",\n  \"Other:Leaf\": \"y\",\n}\n",
            Encoding.UTF8.GetString(bytes[Bom.Length..]));
    }

    [Fact]
    public async Task AppSettingsLocal_Patch_NewKeyInNestedFile_IsNested_AndGlobalGetsMarker()
    {
        var path = Path.Combine(_root, "appsettings.local.json");
        await File.WriteAllTextAsync(path, "{\n  \"A\": {\n    \"B\": 1\n  }\n}\n");

        await new AppSettingsLocalTarget().PatchAsync(AppSettingsLocal(), new LocalPatch([new("C:D", "v", ConfigScope.Global)], []), default);

        Assert.Equal("{\n  \"A\": {\n    \"B\": 1\n  },\n  \"C\": {\n    \"D\": \"v\" //@global\n  }\n}\n", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task UserSecrets_Patch_UpdatesFlatKeysInPlace_AddsNewKeysFlat_AndKeepsFormatting()
    {
        var target = new UserSecretsTarget();
        var binding = UserSecrets();
        var path = PathHelper.GetSecretsPathFromSecretsId(_secretsId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "{\r\n  \"Db:Password\": \"old\",\r\n  \"Api:Key\": \"k\",\r\n  \"Plain\": \"p\"\r\n}");

        await target.PatchAsync(binding, new LocalPatch([new("Db:Password", "new"), new("Svc:Token", "t")], ["Plain"]), default);

        Assert.Equal("{\r\n  \"Db:Password\": \"new\",\r\n  \"Api:Key\": \"k\",\r\n  \"Svc:Token\": \"t\"\r\n}", await File.ReadAllTextAsync(path));
        Assert.Equal(
            [new LocalValue("Api:Key", "k"), new LocalValue("Db:Password", "new"), new LocalValue("Svc:Token", "t")],
            (await target.ReadAsync(binding, default)).OrderBy(v => v.Key, StringComparer.Ordinal));
    }

    [Fact]
    public async Task UserSecrets_Patch_MissingFile_IsCreated()
    {
        var target = new UserSecretsTarget();

        await target.PatchAsync(UserSecrets(), new LocalPatch([new("A:B", "v")], []), default);

        Assert.Equal([new LocalValue("A:B", "v")], await target.ReadAsync(UserSecrets(), default));
    }

    [Fact]
    public async Task LocalSettings_Patch_TouchesOnlyValues_OtherSectionsStayByteIdentical()
    {
        var path = Path.Combine(_root, "local.settings.json");
        const string head = "{\n  // Functions\n  \"IsEncrypted\": false,\n  \"Values\": {\n";
        const string tail = "  \"Host\": { \"LocalHttpPort\": 7071, \"CORS\": \"*\", },\n  \"ConnectionStrings\": {\n    \"Db\": \"x\"\n  }\n}\n";
        await File.WriteAllTextAsync(path, head + "    \"FUNCTIONS_WORKER_RUNTIME\": \"dotnet-isolated\", // keep\n    \"Api:Url\": \"old\",\n    \"Gone\": \"g\",\n  },\n" + tail);

        await new LocalSettingsTarget().PatchAsync(
            LocalSettings(), new LocalPatch([new("Api:Url", "new", ConfigScope.Global), new("Orders:Limit", "5")], ["Gone"]), default);

        Assert.Equal(
            head + "    \"FUNCTIONS_WORKER_RUNTIME\": \"dotnet-isolated\", // keep\n    \"Api:Url\": \"new\",\n    \"Orders:Limit\": \"5\",\n  },\n" + tail,
            await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task LocalSettings_Patch_NestedValuesAreFoundAndKeptNested()
    {
        var path = Path.Combine(_root, "local.settings.json");
        await File.WriteAllTextAsync(path, "{\n  \"Values\": {\n    \"Api\": {\n      \"Url\": \"old\"\n    }\n  }\n}\n");

        await new LocalSettingsTarget().PatchAsync(LocalSettings(), new LocalPatch([new("Api:Url", "new")], []), default);

        Assert.Equal("{\n  \"Values\": {\n    \"Api\": {\n      \"Url\": \"new\"\n    }\n  }\n}\n", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task LocalSettings_Patch_FileWithoutValuesSection_GetsOne()
    {
        var path = Path.Combine(_root, "local.settings.json");
        await File.WriteAllTextAsync(path, "{\n  \"IsEncrypted\": false\n}\n");

        await new LocalSettingsTarget().PatchAsync(LocalSettings(), new LocalPatch([new("Api:Url", "v")], []), default);

        Assert.Equal("{\n  \"IsEncrypted\": false,\n  \"Values\": {\n    \"Api:Url\": \"v\"\n  }\n}\n", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task LocalSettings_Patch_MissingFile_IsCreatedWithIsEncryptedAndFlatValues()
    {
        var target = new LocalSettingsTarget();

        await target.PatchAsync(LocalSettings(), new LocalPatch([new("Api:Url", "v"), new("A", "1")], []), default);

        var text = await File.ReadAllTextAsync(Path.Combine(_root, "local.settings.json"));
        Assert.Contains("\"IsEncrypted\": false", text);
        Assert.DoesNotContain("@global", text);
        Assert.Equal([new LocalValue("A", "1"), new LocalValue("Api:Url", "v")], await target.ReadAsync(LocalSettings(), default));
    }

    [Theory]
    [InlineData(LocalTargetKind.AppSettingsLocal)]
    [InlineData(LocalTargetKind.LocalSettings)]
    [InlineData(LocalTargetKind.UserSecrets)]
    public async Task UnpatchableFile_IsReportedBlocked_AndNeverWritten(LocalTargetKind kind)
    {
        var (target, binding, path) = Create(kind);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "{ \"A\": ");
        var before = await File.ReadAllBytesAsync(path);

        var check = await target.CheckPatchAsync(binding, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => target.PatchAsync(binding, new LocalPatch([new("A", "1")], []), default));

        Assert.False(check.CanPatch);
        Assert.Contains(Path.GetFileName(path), check.Reason);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task LocalSettings_ValuesThatIsNotAnObject_IsBlocked()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "local.settings.json"), "{ \"Values\": [1] }");

        Assert.False((await new LocalSettingsTarget().CheckPatchAsync(LocalSettings(), default)).CanPatch);
    }

    [Theory]
    [InlineData(LocalTargetKind.AppSettingsLocal)]
    [InlineData(LocalTargetKind.LocalSettings)]
    [InlineData(LocalTargetKind.UserSecrets)]
    public async Task MissingFile_CheckPasses_AndStampHasNoHash(LocalTargetKind kind)
    {
        var (target, binding, path) = Create(kind);

        Assert.True((await target.CheckPatchAsync(binding, default)).CanPatch);
        Assert.Equal(new LocalFileStamp(Path.GetFileName(path), null), await target.StampAsync(binding, default));
    }

    [Theory]
    [InlineData(LocalTargetKind.AppSettingsLocal)]
    [InlineData(LocalTargetKind.LocalSettings)]
    [InlineData(LocalTargetKind.UserSecrets)]
    public async Task StampMismatch_Throws_NamingTheFileOnly_AndWritesNothing(LocalTargetKind kind)
    {
        var (target, binding, path) = Create(kind);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "{\n  \"A\": \"1\"\n}\n");
        var stamp = await target.StampAsync(binding, default);
        await File.WriteAllTextAsync(path, "{\n  \"A\": \"edited by hand\"\n}\n");
        var before = await File.ReadAllBytesAsync(path);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => target.PatchAsync(binding, new LocalPatch([new("A", "2")], []) { ExpectedStamp = stamp }, default));

        Assert.Contains(Path.GetFileName(path), ex.Message);
        Assert.DoesNotContain(_root, ex.Message);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }

    [Theory]
    [InlineData(LocalTargetKind.AppSettingsLocal)]
    [InlineData(LocalTargetKind.LocalSettings)]
    [InlineData(LocalTargetKind.UserSecrets)]
    public async Task MatchingStamp_AllowsThePatch_AndNoTempFileIsLeftBehind(LocalTargetKind kind)
    {
        var (target, binding, path) = Create(kind);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "{\n  \"A\": \"1\"\n}\n");
        var stamp = await target.StampAsync(binding, default);

        await target.PatchAsync(binding, new LocalPatch([new("A", "2")], []) { ExpectedStamp = stamp }, default);

        Assert.NotEqual(stamp, await target.StampAsync(binding, default));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(path)!, "*.tmp"));
    }

    [Fact]
    public async Task StampOfAMissingFile_FailsOnceTheFileAppeared()
    {
        var target = new AppSettingsLocalTarget();
        var stamp = await target.StampAsync(AppSettingsLocal(), default);
        await File.WriteAllTextAsync(Path.Combine(_root, "appsettings.local.json"), "{}");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => target.PatchAsync(AppSettingsLocal(), new LocalPatch([new("A", "1")], []) { ExpectedStamp = stamp }, default));
    }

    [Fact]
    public async Task EveryJsonTarget_IsPatchable()
    {
        Assert.IsAssignableFrom<IPatchableLocalTarget>(new AppSettingsLocalTarget());
        Assert.IsAssignableFrom<IPatchableLocalTarget>(new UserSecretsTarget());
        Assert.IsAssignableFrom<IPatchableLocalTarget>(new LocalSettingsTarget());
        await Task.CompletedTask;
    }

    private (IPatchableLocalTarget Target, LocalTargetBinding Binding, string Path) Create(LocalTargetKind kind) => kind switch
    {
        LocalTargetKind.AppSettingsLocal => (new AppSettingsLocalTarget(), AppSettingsLocal(), Path.Combine(_root, "appsettings.local.json")),
        LocalTargetKind.LocalSettings => (new LocalSettingsTarget(), LocalSettings(), Path.Combine(_root, "local.settings.json")),
        _ => (new UserSecretsTarget(), UserSecrets(), PathHelper.GetSecretsPathFromSecretsId(_secretsId)),
    };

    private LocalTargetBinding AppSettingsLocal() =>
        new(LocalTargetKind.AppSettingsLocal, Path.Combine(_root, "Service.csproj"), LocalFileFormat.NestedJson);

    private LocalTargetBinding LocalSettings() =>
        new(LocalTargetKind.LocalSettings, Path.Combine(_root, "Func.csproj"), LocalFileFormat.FlatDictionary);

    private LocalTargetBinding UserSecrets()
    {
        var csproj = Path.Combine(_root, "Secrets.csproj");
        File.WriteAllText(csproj, $"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><UserSecretsId>{_secretsId}</UserSecretsId></PropertyGroup></Project>""");
        return new(LocalTargetKind.UserSecrets, csproj, LocalFileFormat.NestedJson);
    }
}
