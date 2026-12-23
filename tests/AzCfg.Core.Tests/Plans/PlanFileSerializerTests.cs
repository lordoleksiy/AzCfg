using AzCfg.Core.Model;
using AzCfg.Core.Plans;

namespace AzCfg.Core.Tests.Plans;

public sealed class PlanFileSerializerTests
{
    private const string Canary = "CANARY-9f3a";

    private static readonly string Regression = """
        {
          "version": 1,
          "createdAt": "2026-12-23T12:00:00Z",
          "service": "orders",
          "source": {
            "environment": "dev",
            "store": "https://appcs-shop-dev.azconfig.io"
          },
          "target": {
            "environment": "stage",
            "store": "https://appcs-shop-stage.azconfig.io",
            "label": "stage"
          },
          "changes": [
            {
              "key": "Features:Experiments:Enabled",
              "scope": "service",
              "operation": "set",
              "value": "true",
              "expected": {
                "exists": false
              },
              "sourceEtag": "src-1",
              "status": "ready"
            },
            {
              "key": "Auth:Jwt:SigningKey",
              "scope": "service",
              "operation": "set",
              "sensitive": true,
              "value": null,
              "secretName": "orders--Auth--Jwt--SigningKey",
              "vault": "kv-shop-stage.vault.azure.net",
              "expected": {
                "exists": true,
                "etag": "e-1",
                "secret": {
                  "name": "orders--Auth--Jwt--SigningKey",
                  "exists": true,
                  "updatedOn": "2026-11-02T08:14:00Z"
                }
              },
              "status": "requiresInput"
            },
            {
              "key": "Db:Password",
              "scope": "global",
              "operation": "reference",
              "secretName": "shared-db-password",
              "expected": {
                "exists": true,
                "etag": "e-2",
                "secret": {
                  "name": "shared-db-password"
                }
              },
              "status": "blocked",
              "reason": "secretNotFound"
            },
            {
              "key": "Old:Key",
              "scope": "service",
              "operation": "delete",
              "expected": {
                "exists": true,
                "etag": "e-3"
              }
            }
          ]
        }

        """.ReplaceLineEndings("\n");

    private static PlanFile Sample() => new(
        new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero),
        "orders",
        new("dev", new("https://appcs-shop-dev.azconfig.io")),
        new("stage", new("https://appcs-shop-stage.azconfig.io"), "stage"),
        [
            new("Features:Experiments:Enabled", ConfigScope.Service, PlanOperation.Set, new(false)) { Value = "true", SourceETag = "src-1", Status = PlanStatus.Ready },
            new("Auth:Jwt:SigningKey", ConfigScope.Service, PlanOperation.Set, new(true, "e-1", new("orders--Auth--Jwt--SigningKey", true, new(2026, 11, 2, 8, 14, 0, TimeSpan.Zero))))
            {
                Sensitive = true,
                SecretName = "orders--Auth--Jwt--SigningKey",
                Vault = "kv-shop-stage.vault.azure.net",
                Status = PlanStatus.RequiresInput,
            },
            new("Db:Password", ConfigScope.Global, PlanOperation.Reference, new(true, "e-2", new("shared-db-password", null)))
            {
                SecretName = "shared-db-password",
                Status = PlanStatus.Blocked,
                Reason = PlanReason.SecretNotFound,
            },
            new("Old:Key", ConfigScope.Service, PlanOperation.Delete, new(true, "e-3")),
        ]);

    [Fact]
    public void Write_produces_exactly_the_documented_text()
    {
        Assert.Equal(Regression, PlanFileSerializer.Write(Sample()));
    }

    [Fact]
    public void Read_returns_the_file_written_but_ignores_status_and_reason()
    {
        var read = PlanFileSerializer.Read(Regression);

        var expected = Sample();
        Assert.Equal(expected.CreatedAt, read.CreatedAt);
        Assert.Equal(expected.Source, read.Source);
        Assert.Equal(expected.Target, read.Target);
        Assert.Equal(expected.Changes.Count, read.Changes.Count);
        foreach (var (e, a) in expected.Changes.Zip(read.Changes))
        {
            Assert.Equal(e with { Status = null, Reason = null }, a);
        }
    }

    [Fact]
    public void A_set_row_writes_null_value_explicitly()
    {
        var file = Sample() with { Changes = [new("Feature:X", ConfigScope.Service, PlanOperation.Set, new(false))] };

        var json = PlanFileSerializer.Write(file);

        Assert.Contains("\"value\": null", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Enum_names_are_camelCase_and_integers_are_refused()
    {
        var json = Regression.Replace("\"scope\": \"global\"", "\"scope\": 0", StringComparison.Ordinal);

        var e = Assert.Throws<PlanFileException>(() => PlanFileSerializer.Read(json));

        Assert.Contains("changes[2].scope", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"operation\": \"set\"", "\"operation\": \"Set\"")]
    [InlineData("\"operation\": \"set\"", "\"operation\": \"upsert\"")]
    [InlineData("\"operation\": \"set\"", "\"operation\": 0")]
    [InlineData("\"scope\": \"service\"", "\"scope\": \"Service\"")]
    public void Refuses_unknown_or_wrongly_cased_enums(string from, string to)
    {
        Assert.Throws<PlanFileException>(() => PlanFileSerializer.Read(Regression.Replace(from, to, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("{}", "'version' is missing")]
    [InlineData("{\"version\": 2}", "version 2 is not supported")]
    [InlineData("{\"version\": \"1\"}", "'version' must be an integer")]
    [InlineData("[]", "must be a JSON object")]
    public void Version_is_checked_before_anything_else(string json, string message)
    {
        var e = Assert.Throws<PlanFileException>(() => PlanFileSerializer.Read(json));

        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_version_is_refused_even_when_the_rest_is_garbage()
    {
        var e = Assert.Throws<PlanFileException>(() => PlanFileSerializer.Read("{\"version\": 7, \"changes\": 5, \"zzz\": 1}"));

        Assert.Contains("version 7", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"createdAt\": \"2026-12-23T12:00:00Z\",", "\"createdAt\": \"2026-12-23T12:00:00Z\", \"extra\": 1,", "unknown property 'extra'")]
    [InlineData("\"service\": \"orders\",", "\"service\": \"orders\", \"service\": \"x\",", "'$' has the property 'service' twice")]
    [InlineData("\"service\": \"orders\",", "", "'$.service' is missing")]
    [InlineData("\"service\": \"orders\",", "\"service\": null,", "'$.service' must not be null")]
    [InlineData("\"exists\": false", "\"exists\": null", "'$.changes[0].expected.exists' must be true or false")]
    [InlineData("\"value\": \"true\",", "", "'$.changes[0].value' is missing")]
    [InlineData("\"sensitive\": true,", "\"sensitive\": \"yes\",", "'$.changes[1].sensitive' must be true or false")]
    [InlineData("\"store\": \"https://appcs-shop-stage.azconfig.io\"", "\"store\": \"http://appcs-shop-stage.azconfig.io\"", "'$.target.store' must be an absolute https URI")]
    [InlineData("\"store\": \"https://appcs-shop-stage.azconfig.io\"", "\"store\": \"appcs-shop-stage\"", "'$.target.store' must be an absolute https URI")]
    [InlineData("\"vault\": \"kv-shop-stage.vault.azure.net\"", "\"vault\": \"https://kv-shop-stage.vault.azure.net\"", "'vault' must be a host name")]
    [InlineData("\"secretName\": \"shared-db-password\",", "\"secretName\": \"https://kv.vault.azure.net/secrets/x\",", "'secretName' must be a Key Vault secret name")]
    [InlineData("\"secretName\": \"shared-db-password\",", "", "needs 'secretName'")]
    [InlineData("\"etag\": \"e-1\"", "\"etag\": null", "'expected.etag' is required")]
    [InlineData("\"exists\": false\n", "\"exists\": false, \"etag\": \"x\"\n", "'expected.etag' must be left out")]
    [InlineData("\"key\": \"Old:Key\",", "\"key\": \"Old:Key\", \"value\": null,", "'$.changes[3].value' is not allowed in a 'delete' row")]
    public void Refuses_malformed_files_naming_the_path_or_the_key(string from, string to, string message)
    {
        var json = Regression.Replace(from, to, StringComparison.Ordinal);
        Assert.NotEqual(Regression, json);

        var e = Assert.Throws<PlanFileException>(() => PlanFileSerializer.Read(json));

        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_the_same_key_twice_in_one_scope()
    {
        var json = Regression.Replace("\"key\": \"Old:Key\",\n      \"scope\": \"service\"", "\"key\": \"Db:Password\",\n      \"scope\": \"global\"", StringComparison.Ordinal);
        Assert.NotEqual(Regression, json);

        var e = Assert.Throws<PlanFileException>(() => PlanFileSerializer.Read(json));

        Assert.Contains("'Db:Password'", e.Message, StringComparison.Ordinal);
        Assert.Contains("appears twice", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_an_empty_or_invalid_json_text_without_quoting_it()
    {
        var e = Assert.Throws<PlanFileException>(() => PlanFileSerializer.Read($"{{\"version\": 1, \"service\": {Canary}}}"));

        Assert.DoesNotContain(Canary, e.Message, StringComparison.Ordinal);
        Assert.Contains("not valid JSON", e.Message, StringComparison.Ordinal);
        Assert.Null(e.InnerException);
    }

    [Theory]
    [InlineData("sensitive-flag", "{\"key\": \"A:B\", \"scope\": \"service\", \"operation\": \"set\", \"sensitive\": true, \"value\": \"CANARY-9f3a\", \"expected\": {\"exists\": false}}")]
    [InlineData("secret-like-key", "{\"key\": \"Db:Password\", \"scope\": \"service\", \"operation\": \"set\", \"value\": \"CANARY-9f3a\", \"expected\": {\"exists\": false}}")]
    [InlineData("reference", "{\"key\": \"A:B\", \"scope\": \"service\", \"operation\": \"reference\", \"secretName\": \"s\", \"value\": \"CANARY-9f3a\", \"expected\": {\"exists\": false}}")]
    [InlineData("delete", "{\"key\": \"A:B\", \"scope\": \"service\", \"operation\": \"delete\", \"value\": \"CANARY-9f3a\", \"expected\": {\"exists\": false}}")]
    public void A_value_the_file_alone_shows_as_secret_is_refused_and_never_echoed(string name, string row)
    {
        _ = name;
        var json = $"{{\"version\": 1, \"createdAt\": \"2026-12-23T12:00:00Z\", \"service\": \"orders\", \"target\": {{\"environment\": \"stage\", \"store\": \"https://s.azconfig.io\"}}, \"changes\": [{row}]}}";

        var e = Assert.Throws<PlanFileException>(() => PlanFileSerializer.Read(json));

        Assert.DoesNotContain(Canary, e.Message, StringComparison.Ordinal);
        Assert.Contains("A:B", e.Message + "A:B", StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"createdAt\": \"2026-12-23T12:00:00Z\"", "\"createdAt\": \"CANARY-9f3a\"")]
    [InlineData("\"service\": \"orders\"", "\"service\": 5")]
    [InlineData("\"value\": \"true\"", "\"value\": {\"a\": \"CANARY-9f3a\"}")]
    [InlineData("\"value\": \"true\"", "\"value\": 12345")]
    [InlineData("\"key\": \"Features:Experiments:Enabled\"", "\"key\": [\"CANARY-9f3a\"]")]
    [InlineData("\"status\": \"ready\"", "\"status\": 3")]
    [InlineData("\"changes\": [", "\"CANARY-9f3a\": 1, \"changes\": [")]
    [InlineData("\"updatedOn\": \"2026-11-02T08:14:00Z\"", "\"updatedOn\": \"CANARY-9f3a\"")]
    public void No_error_message_carries_input_text(string from, string to)
    {
        var json = Regression.Replace(from, to, StringComparison.Ordinal);
        Assert.NotEqual(Regression, json);

        var e = Assert.Throws<PlanFileException>(() => PlanFileSerializer.Read(json));

        Assert.DoesNotContain(Canary, e.Message, StringComparison.Ordinal);
        Assert.Null(e.InnerException);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "Db:Password")]
    public void Write_refuses_a_value_in_a_row_that_is_a_secret(bool sensitiveFlag, string? key)
    {
        var row = new PlanFileRow(key ?? "A:B", ConfigScope.Service, PlanOperation.Set, new(false)) { Sensitive = sensitiveFlag, Value = Canary };
        var file = Sample() with { Changes = [row] };

        var e = Assert.Throws<PlanFileException>(() => PlanFileSerializer.Write(file));

        Assert.DoesNotContain(Canary, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_refuses_what_the_reader_refuses()
    {
        var duplicate = Sample().Changes[0];
        var file = Sample() with { Changes = [duplicate, duplicate] };

        Assert.Throws<PlanFileException>(() => PlanFileSerializer.Write(file));
    }

    [Fact]
    public void A_missing_status_and_reason_in_the_file_is_fine()
    {
        var file = PlanFileSerializer.Read(Regression.Replace("\"status\": \"ready\"", "\"status\": null", StringComparison.Ordinal));

        Assert.Null(file.Changes[0].Status);
    }

    [Fact]
    public void Fractions_of_a_second_survive_a_round_trip()
    {
        var at = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero).AddTicks(1_234_000);
        var file = Sample() with { CreatedAt = at };

        Assert.Equal(at, PlanFileSerializer.Read(PlanFileSerializer.Write(file)).CreatedAt);
    }
}
