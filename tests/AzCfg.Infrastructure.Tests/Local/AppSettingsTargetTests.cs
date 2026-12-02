using AzCfg.Core.Abstractions;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Infrastructure.Local;

namespace AzCfg.Infrastructure.Tests.Local;

public sealed class AppSettingsTargetTests : IDisposable
{
    private const string Tracked = """
        {
          // Framework defaults
          "Logging": {
            "LogLevel": {
              "Default": "Information",
            },
          },
          "AllowedHosts": "*",
          "Api": {
            "BaseUrl": "https://old.example", //@global
            "Timeout": "30",
          },
        }
        """;

    private readonly string _root;
    private readonly AppSettingsTarget _target = new();

    public AppSettingsTargetTests()
    {
        _root = Directory.CreateTempSubdirectory("azcfg-appsettings-tests-").FullName;
    }

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort cleanup.
        }
    }

    [Fact]
    public void Kind_IsAppSettings_AndTargetIsPatchable()
    {
        Assert.Equal(LocalTargetKind.AppSettings, _target.Kind);
        Assert.IsAssignableFrom<IPatchableLocalTarget>(_target);
    }

    [Fact]
    public void CanHandle_AppWithAppSettings_ReturnsTrue_LibraryReturnsFalse()
    {
        File.WriteAllText(Path.Combine(_root, "appsettings.json"), "{}");

        Assert.True(_target.CanHandle(Project()));
        Assert.False(_target.CanHandle(Project() with { IsLibrary = true }));
    }

    [Fact]
    public async Task InspectAsync_GitIgnoredAndUntracked_IsStillNotSafeForSecrets()
    {
        RunGit("init");
        File.WriteAllText(FilePath(".gitignore"), "appsettings.json\n");
        File.WriteAllText(FilePath("appsettings.json"), "{}");

        var option = await _target.InspectAsync(Binding(), CancellationToken.None);

        Assert.True(option.Exists);
        Assert.False(option.IsSafeForSecrets);
    }

    [Fact]
    public async Task EnsureGitIgnoredAsync_NeverIgnoresTheTrackedFile()
    {
        RunGit("init");
        File.WriteAllText(FilePath("appsettings.json"), "{}");

        await _target.EnsureGitIgnoredAsync(Binding(), CancellationToken.None);

        Assert.False(File.Exists(FilePath(".gitignore")));
    }

    [Fact]
    public async Task WriteAsync_Throws_TheFileIsOnlyPatched()
    {
        await Assert.ThrowsAsync<NotSupportedException>(() => _target.WriteAsync(Binding(), [new LocalValue("A", "1")], CancellationToken.None));
    }

    [Fact]
    public async Task PatchAsync_KeepsUnmanagedKeysAndComments_AndReadsBackMergedValues()
    {
        await File.WriteAllTextAsync(FilePath("appsettings.json"), Tracked.ReplaceLineEndings("\n"));

        await _target.PatchAsync(Binding(), new LocalPatch(
            [new LocalValue("Api:BaseUrl", "https://new.example", ConfigScope.Global), new LocalValue("Api:Retries", "3")],
            ["Api:Timeout"]), CancellationToken.None);

        Assert.Equal("""
            {
              // Framework defaults
              "Logging": {
                "LogLevel": {
                  "Default": "Information",
                },
              },
              "AllowedHosts": "*",
              "Api": {
                "BaseUrl": "https://new.example", //@global
                "Retries": "3",
              },
            }
            """.ReplaceLineEndings("\n"), await File.ReadAllTextAsync(FilePath("appsettings.json")));
        var read = await _target.ReadAsync(Binding(), CancellationToken.None);
        Assert.Equal(
            [
                new LocalValue("AllowedHosts", "*"),
                new LocalValue("Api:BaseUrl", "https://new.example", ConfigScope.Global),
                new LocalValue("Api:Retries", "3"),
                new LocalValue("Logging:LogLevel:Default", "Information"),
            ],
            read.OrderBy(v => v.Key, StringComparer.Ordinal));
    }

    [Fact]
    public async Task PatchAsync_WritesThroughATempFile_AndLeavesNoTempFileBehind()
    {
        byte[] bom = [0xEF, 0xBB, 0xBF];
        await File.WriteAllBytesAsync(FilePath("appsettings.json"), [.. bom, .. "{\r\n  \"A\": \"1\"\r\n}"u8]);

        await _target.PatchAsync(Binding(), new LocalPatch([new LocalValue("B", "2")], []), CancellationToken.None);
        await _target.PatchAsync(Binding("appsettings.Development.json"), new LocalPatch([new LocalValue("C", "3")], []), CancellationToken.None);

        var written = await File.ReadAllBytesAsync(FilePath("appsettings.json"));
        Assert.Equal([.. bom, .. "{\r\n  \"A\": \"1\",\r\n  \"B\": \"2\"\r\n}"u8], written);
        Assert.Equal(
            ["appsettings.Development.json", "appsettings.json"],
            Directory.GetFiles(_root).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task PatchAsync_NothingChanges_LeavesTheFileUntouched()
    {
        var path = FilePath("appsettings.json");
        await File.WriteAllTextAsync(path, Tracked);
        var written = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, written);

        await _target.PatchAsync(Binding(), new LocalPatch([new LocalValue("Api:Timeout", "30")], ["Missing"]), CancellationToken.None);

        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public async Task PatchAsync_MissingFile_CreatesIt()
    {
        LocalValue[] values = [new LocalValue("Api:BaseUrl", "https://x"), new LocalValue("Shared", "1", ConfigScope.Global)];

        await _target.PatchAsync(Binding(), new LocalPatch(values, []), CancellationToken.None);

        Assert.Equal(JsonProjection.ToNestedJsonText(values), await File.ReadAllTextAsync(FilePath("appsettings.json")));
        Assert.Equal(values, (await _target.ReadAsync(Binding(), CancellationToken.None)).OrderBy(v => v.Key, StringComparer.Ordinal));
    }

    [Fact]
    public async Task CheckPatchAsync_MissingOrValidFile_CanPatch()
    {
        Assert.True((await _target.CheckPatchAsync(Binding(), CancellationToken.None)).CanPatch);

        await File.WriteAllTextAsync(FilePath("appsettings.json"), Tracked);

        Assert.True((await _target.CheckPatchAsync(Binding(), CancellationToken.None)).CanPatch);
    }

    [Fact]
    public async Task UnpatchableFile_IsBlockedWithReason_AndPatchLeavesTheBytesUntouched()
    {
        var path = FilePath("appsettings.json");
        byte[] bytes = [.. "{ \"Secret\": \"canary-value\", \"secret\": \"2\" }"u8];
        await File.WriteAllBytesAsync(path, bytes);

        var check = await _target.CheckPatchAsync(Binding(), CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _target.PatchAsync(Binding(), new LocalPatch([new LocalValue("A", "1")], []), CancellationToken.None));

        Assert.False(check.CanPatch);
        Assert.StartsWith("appsettings.json cannot be patched in place:", check.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("canary-value", check.Reason, StringComparison.Ordinal);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task FileName_EnvironmentFile_IsPatchedAndRead_DefaultFileStaysUntouched()
    {
        await File.WriteAllTextAsync(FilePath("appsettings.json"), Tracked);
        await File.WriteAllTextAsync(FilePath("appsettings.Development.json"), "{\n  \"A\": \"1\"\n}");
        var binding = Binding("appsettings.Development.json");

        await _target.PatchAsync(binding, new LocalPatch([new LocalValue("B", "2")], []), CancellationToken.None);

        Assert.Equal(Tracked, await File.ReadAllTextAsync(FilePath("appsettings.json")));
        Assert.Equal("{\n  \"A\": \"1\",\n  \"B\": \"2\"\n}", await File.ReadAllTextAsync(FilePath("appsettings.Development.json")));
        Assert.Equal(
            [new LocalValue("A", "1"), new LocalValue("B", "2")],
            (await _target.ReadAsync(binding, CancellationToken.None)).OrderBy(v => v.Key, StringComparer.Ordinal));
        Assert.True((await _target.InspectAsync(binding, CancellationToken.None)).Exists);
    }

    [Fact]
    public async Task FileName_ExistingFileWithDifferentCase_KeepsItsName()
    {
        await File.WriteAllTextAsync(FilePath("appsettings.staging.json"), "{}");

        await _target.PatchAsync(Binding("appsettings.Staging.json"), new LocalPatch([new LocalValue("A", "1")], []), CancellationToken.None);

        Assert.Equal(["appsettings.staging.json"], Directory.GetFiles(_root, "*.json").Select(Path.GetFileName));
    }

    private ProjectInfo Project() => new(_root, FilePath("Service.csproj"), "Service", IsAzureFunctions: false, UserSecretsId: null);

    private LocalTargetBinding Binding(string? fileName = null) =>
        new(LocalTargetKind.AppSettings, FilePath("Service.csproj"), LocalFileFormat.NestedJson, fileName);

    private string FilePath(string fileName) => Path.Combine(_root, fileName);

    private void RunGit(params string[] arguments)
    {
        using var process = new System.Diagnostics.Process
        {
            StartInfo = new System.Diagnostics.ProcessStartInfo("git")
            {
                WorkingDirectory = _root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            },
        };
        foreach (var argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        process.Start();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {process.StandardError.ReadToEnd()}");
        }
    }
}
