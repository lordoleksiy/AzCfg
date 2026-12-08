using System.Text;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;
using AzCfg.Infrastructure.InMemory;
using AzCfg.Infrastructure.Local;
using Microsoft.Extensions.Configuration.UserSecrets;

namespace AzCfg.Infrastructure.Tests.Local;

/// <summary>ADR 0021 D2: the File lens text is the real file, never filtered, with secret values masked before it leaves the reader.</summary>
public sealed class LocalFileTextReaderTests : IDisposable
{
    private const string Canary = "s3cr3t-CANARY";

    private readonly string _root = Directory.CreateTempSubdirectory("azcfg-filetext-tests-").FullName;
    private readonly string _secretsId = $"azcfg-tests-{Guid.NewGuid():N}";
    private readonly LocalFileTextReader _reader = new([new AppSettingsLocalTarget(), new AppSettingsTarget(), new LocalSettingsTarget(), new UserSecretsTarget()]);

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
    public async Task ValuesTarget_TextIsTheRealFile_WithCommentsAndSpansOfEveryKey()
    {
        const string text = "{\n  // keep me\n  \"Api\": {\n    \"Url\": \"https://x\", // trailing\n    \"Retries\": 3\n  },\n  \"Flat:Key\": true,\n  \"List\": [ \"a\" ]\n}\n";
        await File.WriteAllTextAsync(Path.Combine(_root, "appsettings.local.json"), text);

        var result = await _reader.ReadAsync(Values(), Binding(Values(), UserSecrets()), default);

        Assert.Equal(text, result.Text);
        Assert.Null(result.Unreadable);
        Assert.Equal(["Api:Url", "Api:Retries", "Flat:Key", "List:0"], result.Spans.Select(s => s.Key));
        var url = result.Spans[0];
        Assert.Equal("\"https://x\"", text.Substring(url.Start, url.Length));
        Assert.Equal(4, url.Line);
        Assert.False(url.IsMasked);
        Assert.Equal(7, result.Spans[2].Line);
    }

    [Fact]
    public async Task UserSecrets_EveryValueMasked_CommentsKept_NoCanaryAnywhere()
    {
        var secrets = UserSecrets();
        var path = PathHelper.GetSecretsPathFromSecretsId(_secretsId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, $"{{\n  // note\n  \"Db:Password\": \"{Canary}\",\n  \"Feature\": {{ \"Port\": 1{Canary.Length} }},\n  \"Plain\": \"{Canary}-2\"\n}}");

        var result = await _reader.ReadAsync(secrets, Binding(Values(), secrets), default);

        Assert.DoesNotContain(Canary, result.Text);
        Assert.DoesNotContain("113", result.Text);
        Assert.Contains("// note", result.Text);
        Assert.All(result.Spans, s => Assert.True(s.IsMasked));
        Assert.All(result.Spans, s => Assert.Equal("\"***\"", result.Text!.Substring(s.Start, s.Length)));
        Assert.Equal(["Db:Password", "Feature:Port", "Plain"], result.Spans.Select(s => s.Key));
    }

    [Fact]
    public async Task SeparateSecretsTarget_AppSettingsLocal_EveryValueMasked()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "appsettings.local.json"), $"{{ \"Feature:Enabled\": \"{Canary}\" }}");

        var result = await _reader.ReadAsync(Values(), Binding(Functions(), Values()), default);

        Assert.DoesNotContain(Canary, result.Text);
        Assert.True(result.Spans.Single().IsMasked);
    }

    [Fact]
    public async Task SharedLocalSettings_MasksSecretLikeKeysInValuesAndConnectionStrings_ShowsTheRest()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "local.settings.json"),
            $"{{\n  \"IsEncrypted\": false,\n  \"Values\": {{\n    \"Db:Password\": \"{Canary}\",\n    \"Feature:Enabled\": \"yes\"\n  }},\n  \"ConnectionStrings\": {{ \"Main\": \"{Canary}-cs\" }}\n}}");
        var functions = Functions();

        var result = await _reader.ReadAsync(functions, Binding(functions, functions), default);

        Assert.DoesNotContain(Canary, result.Text);
        Assert.Contains("\"Feature:Enabled\": \"yes\"", result.Text);
        Assert.Contains("\"IsEncrypted\": false", result.Text);
        Assert.Equal(["Db:Password", "Feature:Enabled"], result.Spans.Select(s => s.Key));
        Assert.Equal([true, false], result.Spans.Select(s => s.IsMasked));
    }

    [Fact]
    public async Task KvReference_ValueAlwaysMasked_SpanCoversTheObject()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "appsettings.local.json"), $"{{ \"Db\": {{ \"@kv\": \"orders--Db\", \"value\": \"{Canary}\" }} }}");

        var result = await _reader.ReadAsync(Values(), Binding(Values(), UserSecrets()), default);

        Assert.DoesNotContain(Canary, result.Text);
        Assert.Contains("\"@kv\": \"orders--Db\"", result.Text);
        var span = Assert.Single(result.Spans);
        Assert.Equal("Db", span.Key);
        Assert.True(span.IsMasked);
        Assert.StartsWith("{", result.Text!.Substring(span.Start, span.Length));
    }

    [Fact]
    public async Task NonAsciiBeforeASpan_OffsetsAreInChars()
    {
        const string text = "﻿{ \"Назва\": \"Привіт\", \"B\": \"x\" }";
        await File.WriteAllTextAsync(Path.Combine(_root, "appsettings.local.json"), text, new UTF8Encoding(false));

        var result = await _reader.ReadAsync(Values(), Binding(Values(), UserSecrets()), default);

        var b = result.Spans.Single(s => s.Key == "B");
        Assert.Equal("\"x\"", result.Text!.Substring(b.Start, b.Length));
    }

    [Fact]
    public async Task Missing_EmptyTextNoSpansNullHash()
    {
        var result = await _reader.ReadAsync(Values(), Binding(Values(), UserSecrets()), default);

        Assert.Equal("", result.Text);
        Assert.Empty(result.Spans);
        Assert.Null(result.Stamp.Hash);
        Assert.Equal("appsettings.local.json", result.Stamp.FileName);
    }

    [Fact]
    public async Task Stamp_EqualsTheTargetStamp()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "appsettings.local.json"), "{ \"A\": 1 }");

        var result = await _reader.ReadAsync(Values(), Binding(Values(), UserSecrets()), default);

        Assert.Equal(await new AppSettingsLocalTarget().StampAsync(Values(), default), result.Stamp);
    }

    [Fact]
    public async Task Unparseable_ValuesFile_RawTextWithReason()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "appsettings.local.json"), "{ \"A\": ");

        var result = await _reader.ReadAsync(Values(), Binding(Values(), UserSecrets()), default);

        Assert.Equal("{ \"A\": ", result.Text);
        Assert.NotNull(result.Unreadable);
        Assert.Empty(result.Spans);
    }

    [Fact]
    public async Task Unparseable_SecretsFile_TextWithheld()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "appsettings.local.json"), $"{{ \"A\": \"{Canary}\" ");

        var result = await _reader.ReadAsync(Values(), Binding(Functions(), Values()), default);

        Assert.Null(result.Text);
        Assert.NotNull(result.Unreadable);
        Assert.DoesNotContain(Canary, result.Unreadable);
    }

    [Fact]
    public async Task Reveal_ReturnsOneKeysValue_KvValue_NullWhenMissing()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "appsettings.local.json"), "{ \"Api\": { \"Key\": \"k1\" }, \"Db\": { \"@kv\": \"n\", \"value\": \"v2\" } }");

        Assert.Equal("k1", (await _reader.RevealAsync(Values(), "api:key", default))!.Reveal());
        Assert.Equal("v2", (await _reader.RevealAsync(Values(), "Db", default))!.Reveal());
        Assert.Null(await _reader.RevealAsync(Values(), "Nope", default));
    }

    [Fact]
    public async Task TargetWithoutAFile_RenderedFromItsValues_Masked()
    {
        var secrets = new LocalTargetBinding(LocalTargetKind.UserSecrets, "/repo/Service.csproj", LocalFileFormat.NestedJson);
        var memory = new InMemoryLocalTarget();
        await memory.WriteAsync(secrets, [new("Db:Password", Canary)], default);
        var reader = new LocalFileTextReader([memory]);

        var result = await reader.ReadAsync(secrets, Binding(Values(), secrets), default);

        Assert.DoesNotContain(Canary, result.Text);
        Assert.Equal("Db:Password", Assert.Single(result.Spans).Key);
        Assert.Equal(Canary, (await reader.RevealAsync(secrets, "Db:Password", default))!.Reveal());
    }

    private LocalTargetBinding Values() => new(LocalTargetKind.AppSettingsLocal, Path.Combine(_root, "Service.csproj"), LocalFileFormat.NestedJson);

    private LocalTargetBinding Functions() => new(LocalTargetKind.LocalSettings, Path.Combine(_root, "Service.csproj"), LocalFileFormat.FlatDictionary);

    private LocalTargetBinding UserSecrets()
    {
        var csproj = Path.Combine(_root, "Service.csproj");
        File.WriteAllText(csproj, $"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><UserSecretsId>{_secretsId}</UserSecretsId></PropertyGroup></Project>""");
        return new(LocalTargetKind.UserSecrets, csproj, LocalFileFormat.NestedJson);
    }

    private static ProjectBinding Binding(LocalTargetBinding values, LocalTargetBinding secrets) =>
        new("/repo", "orders", values, secrets, new Dictionary<string, Uri>());
}
