using System.Text;
using AzCfg.Core.Model;
using AzCfg.Infrastructure.Local;

namespace AzCfg.Infrastructure.Tests.Local;

public sealed class JsonPatcherTests
{
    private const string Framework = """
        {
          // Framework defaults, not managed by azcfg
          "Logging": {
            "LogLevel": {
              "Default": "Information", // keep me
              "Microsoft.AspNetCore": "Warning",
            },
          },
          "AllowedHosts": "*",
          /* managed by azcfg */
          "Api": {
            "BaseUrl": "https://old.example", //@global
            "Timeout": 30,
          },
        }
        """;

    [Fact]
    public void Apply_UpdatesAndAppendsManagedKeys_KeepsCommentsTrailingCommasOrderMarkersAndUnmanagedKeys()
    {
        var patched = Patch(Framework, Set(
            new LocalValue("Api:BaseUrl", "https://new.example", ConfigScope.Global),
            new LocalValue("Api:Timeout", "60"),
            new LocalValue("Api:Retries", "3"),
            new LocalValue("Feature:Enabled", "true")));

        Assert.Equal(Lf("""
            {
              // Framework defaults, not managed by azcfg
              "Logging": {
                "LogLevel": {
                  "Default": "Information", // keep me
                  "Microsoft.AspNetCore": "Warning",
                },
              },
              "AllowedHosts": "*",
              /* managed by azcfg */
              "Api": {
                "BaseUrl": "https://new.example", //@global
                "Timeout": 60,
                "Retries": "3",
              },
              "Feature": {
                "Enabled": "true"
              },
            }
            """), patched);
    }

    [Fact]
    public void Apply_ValuesThatAlreadyReadTheSame_ReturnsTheSameBytes()
    {
        var file = Bytes(Lf("""
            {
              "Port": 5000, // number
              "On": true,
              "Name": "aA" //@global
            }
            """));

        var patched = JsonPatcher.Apply(file, Set(
            new LocalValue("Port", "5000"),
            new LocalValue("on", "True"),
            new LocalValue("Name", "aA", ConfigScope.Global)));

        Assert.Same(file, patched);
    }

    [Fact]
    public void Apply_RemovesManagedKeys_FixesTheCommaAndPrunesEmptiedObjects()
    {
        var patched = Patch("""
            {
              "Logging": { "LogLevel": { "Default": "Information" } },
              "Api": {
                "BaseUrl": "https://x", //@global
                "Timeout": "30"
              },
              "Old": {
                "Gone": "1"
              }
            }
            """, new LocalPatch([], ["Api:Timeout", "Old:Gone", "Missing:Key", "Logging"]));

        Assert.Equal(Lf("""
            {
              "Logging": { "LogLevel": { "Default": "Information" } },
              "Api": {
                "BaseUrl": "https://x" //@global
              }
            }
            """), patched);
    }

    [Fact]
    public void Apply_TrailingCommaStyle_KeepsTheCommaOfTheNewLastMember()
    {
        var patched = Patch("""
            {
              "A": "1",
              "B": "2",
            }
            """, new LocalPatch([], ["B"]));

        Assert.Equal(Lf("""
            {
              "A": "1",
            }
            """), patched);
    }

    [Fact]
    public void Apply_RemoveAndAddInOneObject_AppendsAfterTheLastKeptMember()
    {
        var patched = Patch("""
            {
              "A": "1",
              "B": "2"
            }
            """, new LocalPatch([new LocalValue("C", "3")], ["B"]));

        Assert.Equal(Lf("""
            {
              "A": "1",
              "C": "3"
            }
            """), patched);
    }

    [Theory]
    [InlineData("""{ "a": 1, "b": 2 }""", "", """{ "a": 1, "c": "3" }""")]
    [InlineData("""{ "A": { "x": 1, "y": 2 } }""", "A:", """{ "A": { "x": 1, "c": "3" } }""")]
    [InlineData("""{ "a": 1, "b": 2, }""", "", """{ "a": 1, "c": "3", }""")]
    public void Apply_RemoveAndAddInOneObject_MembersOnOneLine_AppendsAfterTheLastKeptMember(string json, string prefix, string expected)
    {
        var removed = prefix.Length == 0 ? "b" : prefix + "y";

        var patched = Patch(json, new LocalPatch([new LocalValue(prefix + "c", "3")], [removed]));

        Assert.Equal(expected, patched);
    }

    [Fact]
    public void Apply_JsonStringTrue_DiffersFromTrueWithOtherCase_AndIsUpdated()
    {
        Assert.Equal("""{ "A": "True" }""", Patch("""{ "A": "true" }""", Set(new LocalValue("A", "True"))));
    }

    [Theory]
    [InlineData("True")]
    [InlineData("true")]
    public void Apply_JsonLiteralTrue_ReadsAsTrue_AndIsLeftAsWritten(string value)
    {
        var file = Bytes("""{ "A": true }""");

        Assert.Same(file, JsonPatcher.Apply(file, Set(new LocalValue("A", value))));
    }

    [Fact]
    public void Apply_NewGlobalKey_GetsGlobalMarker_AndScopeChangesMoveMarkers()
    {
        var patched = Patch("""
            {
              "A": "1",
              "B": "2" //@global
            }
            """, Set(new LocalValue("A", "1", ConfigScope.Global), new LocalValue("B", "2"), new LocalValue("C", "3", ConfigScope.Global)));

        Assert.Equal(Lf("""
            {
              "A": "1", //@global
              "B": "2",
              "C": "3" //@global
            }
            """), patched);
    }

    [Fact]
    public void Apply_SingleLineObjects_PatchesInline()
    {
        var patched = Patch(
            """{ "Logging": { "LogLevel": { "Default": "Information" } }, "A": "1" }""",
            Set(new LocalValue("Logging:LogLevel:Custom", "Debug"), new LocalValue("B", "2", ConfigScope.Global)));

        Assert.Equal(
            """{ "Logging": { "LogLevel": { "Default": "Information", "Custom": "Debug" } }, "A": "1", "B": "2" /*@global*/ }""",
            patched);
    }

    [Fact]
    public void Apply_InlineMemberRemoved_DropsItsSpanAndComma()
    {
        var patched = Patch("""{ "A": "1", "B": "2", "C": "3" }""", new LocalPatch([], ["B", "C"]));

        Assert.Equal("""{ "A": "1" }""", patched);
    }

    [Fact]
    public void Apply_DetectsIndentation_ForNewNestedObjects()
    {
        var patched = Patch("""
            {
                "A": {
                    "B": "1"
                }
            }
            """, Set(new LocalValue("C:D", "2"), new LocalValue("C:E", "3")));

        Assert.Equal(Lf("""
            {
                "A": {
                    "B": "1"
                },
                "C": {
                    "D": "2",
                    "E": "3"
                }
            }
            """), patched);
    }

    [Fact]
    public void Apply_CommentBeforeClosingBrace_AppendsAfterTheLastMember()
    {
        var patched = Patch("""
            {
              "A": "1"
              // end
            }
            """, Set(new LocalValue("B", "2")));

        Assert.Equal(Lf("""
            {
              "A": "1",
              "B": "2"
              // end
            }
            """), patched);
    }

    [Theory]
    [InlineData("{\n  \"A\": {}\n}", "{\n  \"A\": {\n    \"B\": \"v\"\n  }\n}")]
    [InlineData("{\n  \"A\": {\n  }\n}", "{\n  \"A\": {\n    \"B\": \"v\"\n  }\n}")]
    public void Apply_EmptyObject_GetsTheKeyOnItsOwnLine(string json, string expected)
    {
        Assert.Equal(expected, Patch(json, Set(new LocalValue("A:B", "v"))));
    }

    [Fact]
    public void Apply_EmptyRoot_UsesTheDefaultIndent()
    {
        var patched = Patch("{}", Set(new LocalValue("A:B", "v")));

        Assert.Equal("{\n  \"A\": {\n    \"B\": \"v\"\n  }\n}".ReplaceLineEndings(), patched);
    }

    [Fact]
    public void Apply_LastRootKeyRemoved_LeavesAnEmptyObject()
    {
        Assert.Equal("{\n}", Patch("{\n  \"A\": \"1\"\n}", new LocalPatch([], ["A"])));
    }

    [Fact]
    public void Apply_CaseDiffers_UpdatesTheExistingKey()
    {
        var patched = Patch("""
            {
              "Logging": {
                "LogLevel": {
                  "Default": "Information"
                }
              }
            }
            """, Set(new LocalValue("logging:loglevel:default", "Debug")));

        Assert.Equal(Lf("""
            {
              "Logging": {
                "LogLevel": {
                  "Default": "Debug"
                }
              }
            }
            """), patched);
    }

    [Theory]
    [InlineData("Port", "5001", "5001")]
    [InlineData("Port", "abc", "\"abc\"")]
    [InlineData("On", "False", "false")]
    [InlineData("On", "yes", "\"yes\"")]
    public void Apply_NumberOrBoolean_StaysUnquotedOnlyForTheSameKind(string key, string value, string written)
    {
        var patched = Patch("""{ "Port": 5000, "On": true }""", Set(new LocalValue(key, value)));

        Assert.Contains($"\"{key}\": {written}", patched, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_CrLfAndBom_ArePreserved()
    {
        var file = Encoding.UTF8.GetPreamble().Concat(Bytes("{\r\n  \"A\": \"1\"\r\n}\r\n")).ToArray();

        var patched = JsonPatcher.Apply(file, Set(new LocalValue("B:C", "2")));

        Assert.Equal(
            [.. Encoding.UTF8.GetPreamble(), .. Bytes("{\r\n  \"A\": \"1\",\r\n  \"B\": {\r\n    \"C\": \"2\"\r\n  }\r\n}\r\n")],
            patched);
    }

    [Fact]
    public void Apply_ArrayElements_UpdateAppendAndRemoveFromTheEnd()
    {
        const string Json = """{ "Hosts": [ "a", "b" ], "X": "1" }""";

        Assert.Equal("""{ "Hosts": [ "a", "c" ], "X": "1" }""", Patch(Json, Set(new LocalValue("Hosts:1", "c"))));
        Assert.Equal("""{ "Hosts": [ "a", "b", "d" ], "X": "1" }""", Patch(Json, Set(new LocalValue("Hosts:2", "d"))));
        Assert.Equal("""{ "Hosts": [ "a" ], "X": "1" }""", Patch(Json, new LocalPatch([], ["Hosts:1"])));
        Assert.Equal("""{ "X": "1" }""", Patch(Json, new LocalPatch([], ["Hosts:0", "Hosts:1"])));
    }

    [Theory]
    [InlineData("Hosts:3", null)]
    [InlineData("Hosts:x", null)]
    [InlineData(null, "Hosts:0")]
    public void Apply_ArrayChangeThatWouldRenumber_Throws(string? set, string? remove)
    {
        var file = Bytes("""{ "Hosts": [ "a", "b" ] }""");
        var patch = new LocalPatch(set is null ? [] : [new LocalValue(set, "v")], remove is null ? [] : [remove]);

        Assert.Throws<InvalidOperationException>(() => JsonPatcher.Apply(file, patch));
    }

    [Theory]
    [InlineData("Logging")]
    [InlineData("AllowedHosts:X")]
    public void Apply_KeyConflictsWithTheFile_Throws(string key)
    {
        var file = Bytes("""{ "Logging": { "Default": "x" }, "AllowedHosts": "*" }""");

        var ex = Assert.Throws<InvalidOperationException>(() => JsonPatcher.Apply(file, Set(new LocalValue(key, "canary-value"))));

        Assert.DoesNotContain("canary-value", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_DuplicateKeyInPatch_Throws()
    {
        Assert.Throws<ArgumentException>(() => JsonPatcher.Apply(Bytes("{}"), Set(new LocalValue("A", "1"), new LocalValue("a", "2"))));
    }

    [Theory]
    [InlineData("""{ "A": "canary-value", }  x""", "not valid JSON")]
    [InlineData("""{ "A": """, "not valid JSON")]
    [InlineData("""[ "canary-value" ]""", "root is not a JSON object")]
    [InlineData("""{ "A": { "B": "canary-value", "b": "2" } }""", "'A:b' appears more than once")]
    [InlineData("""{ "A:B": "canary-value", "A": { "b": "2" } }""", "'A:b' appears more than once")]
    [InlineData("", "not valid JSON")]
    public void Check_UnpatchableFile_IsBlockedWithValueFreeReason(string json, string reason)
    {
        var check = JsonPatcher.Check(Bytes(json));

        Assert.False(check.CanPatch);
        Assert.Contains(reason, check.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("canary-value", check.Reason, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => JsonPatcher.Apply(Bytes(json), Set(new LocalValue("Z", "1"))));
    }

    [Fact]
    public void Check_InvalidUtf8_IsBlocked()
    {
        var check = JsonPatcher.Check([(byte)'{', 0xFF, (byte)'}']);

        Assert.False(check.CanPatch);
    }

    [Fact]
    public void Check_JsonWithCommentsAndTrailingCommas_CanPatch()
    {
        Assert.True(JsonPatcher.Check(Bytes(Framework)).CanPatch);
    }

    private static LocalPatch Set(params LocalValue[] values) => new(values, []);

    private static string Patch(string json, LocalPatch patch) =>
        Encoding.UTF8.GetString(JsonPatcher.Apply(Bytes(Lf(json)), patch));

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Lf(string text) => text.ReplaceLineEndings("\n");
}
