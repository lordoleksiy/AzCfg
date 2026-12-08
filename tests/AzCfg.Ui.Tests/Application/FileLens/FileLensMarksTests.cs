using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;
using AzCfg.Ui.Application.FileLens;

namespace AzCfg.Ui.Tests.Application.FileLens;

/// <summary>ADR 0021 D1: gutter marks of the File lens are the key model joined to the file's value spans by key.</summary>
public sealed class FileLensMarksTests
{
    private static readonly LocalTargetBinding Values = new(LocalTargetKind.AppSettingsLocal, "/repo/Api/Api.csproj", LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Secrets = new(LocalTargetKind.UserSecrets, "/repo/Api/Api.csproj", LocalFileFormat.NestedJson);
    private static readonly LocalTargetBinding Tracked = new(LocalTargetKind.AppSettings, "/repo/Api/Api.csproj", LocalFileFormat.NestedJson);
    private static readonly ProjectBinding Binding = new("/repo", "api", Values, Secrets, new Dictionary<string, Uri>());

    private static LocalFileText Text(params (string Key, int Line)[] spans) =>
        new("{}", [.. spans.Select(s => new LocalValueSpan(s.Key, 0, 1, s.Line, false))], new LocalFileStamp("f", "h"));

    private static ConfigRow Row(string key, DiffKind? status, ConfigScope scope = ConfigScope.Service) =>
        new(key, status, false, false, new LocalCell("v", false, Values, scope), null);

    [Fact]
    public void BoundFile_SyncStateBadges()
    {
        var marks = FileLensMarks.From(Text(("A", 2), ("B", 3), ("C", 4), ("D", 5), ("E", 6)), Values, Binding,
            [Row("A", DiffKind.LocalAdded), Row("B", DiffKind.LocalModified), Row("C", DiffKind.RemoteModified), Row("D", DiffKind.Conflict), Row("E", DiffKind.Unchanged)], new HashSet<string>());

        Assert.Equal([[FileLensBadge.Added], [FileLensBadge.Modified], [FileLensBadge.Pull], [FileLensBadge.Conflict], []],
            marks.Select(m => m.Badges.ToArray()));
        Assert.Equal([2, 3, 4, 5, 6], marks.Select(m => m.Line));
    }

    [Fact]
    public void IncludedFile_NoSyncBadges_KeyModelBadgesStay()
    {
        var row = Row("A", DiffKind.LocalModified, ConfigScope.Global) with { OverriddenBy = "appsettings.Development.json", HasProblem = true, IsUnmanaged = true };

        var mark = Assert.Single(FileLensMarks.From(Text(("A", 1)), Tracked, Binding, [row], new HashSet<string> { "A" }));

        Assert.Equal([FileLensBadge.Unmanaged, FileLensBadge.Overridden, FileLensBadge.Global, FileLensBadge.Problem, FileLensBadge.Draft], mark.Badges);
    }

    [Fact]
    public void KeyWithoutRow_HasAMarkWithoutBadges_JoinIsOrdinalThenIgnoringCase()
    {
        var marks = FileLensMarks.From(Text(("x", 1), ("Missing", 2)), Values, Binding, [Row("X", DiffKind.LocalAdded)], new HashSet<string>());

        Assert.Equal([FileLensBadge.Added], marks[0].Badges);
        Assert.Equal("X", marks[0].RowKey);
        Assert.Empty(marks[1].Badges);
        Assert.Null(marks[1].RowKey);
    }

    [Fact]
    public void Duplicate_IsMarked()
    {
        var row = Row("A", DiffKind.Unchanged) with { Copies = new AzCfg.Core.Duplicates.LocalCopies("A", []) };

        Assert.Equal([FileLensBadge.Duplicate], Assert.Single(FileLensMarks.From(Text(("A", 1)), Values, Binding, [row], new HashSet<string>())).Badges);
    }
}
