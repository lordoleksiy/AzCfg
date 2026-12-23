using AzCfg.Core.Plans;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Commands;

/// <summary>
/// The CLI side of plan files (ADR 0024 D6): reads a file with one clean error, and emits a made plan to stdout or to a file.
/// The only place in the CLI that calls <see cref="PlanFileSerializer"/>.
/// </summary>
public static class PlanFiles
{
    public static async Task<PlanFile> ReadAsync(string path, CancellationToken ct)
    {
        string json;
        try
        {
            json = await File.ReadAllTextAsync(path, ct);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new InvalidOperationException($"Plan file '{path}' does not exist.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Plan file '{path}' cannot be read: {e.Message}");
        }

        try
        {
            return PlanFileSerializer.Read(json);
        }
        catch (PlanFileException e)
        {
            throw new PlanFileException($"Plan file '{path}': {e.Message}", e);
        }
    }

    /// <summary>
    /// Without a file name the plan goes to stdout and nothing else does. With one it is written there (an existing file only with
    /// <paramref name="yes"/> or after a prompt, never when not interactive or with <paramref name="json"/>), and a summary and the
    /// next steps follow; <paramref name="json"/> prints the plan as well instead. Returns the exit code.
    /// </summary>
    public static async Task<int> EmitAsync(IAnsiConsole console, PlanFile file, FlagValue<string> plan, bool json, bool yes, CancellationToken ct)
    {
        var text = PlanFileSerializer.Write(file);
        if (plan.Value is not { Length: > 0 } name)
        {
            console.Profile.Out.Writer.WriteLine(text);
            return 0;
        }

        var path = Path.GetFullPath(name);
        if (File.Exists(path) && !yes)
        {
            if (json || !console.Profile.Capabilities.Interactive)
            {
                throw new InvalidOperationException($"'{path}' exists; pass --yes to overwrite it.");
            }

            if (!console.Confirm($"[yellow]{Markup.Escape(path)} exists.[/] Overwrite it?", false))
            {
                console.MarkupLine("Cancelled.");
                return 1;
            }
        }

        if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllTextAsync(path, text + Environment.NewLine, ct);
        if (json)
        {
            console.Profile.Out.Writer.WriteLine(text);
            return 0;
        }

        var quoted = Quote(path);
        console.MarkupLineInterpolated($"Plan written to {path}: {Summary(file)}.");
        console.MarkupLineInterpolated($"Review and complete it: azcfg ui --review {quoted}");
        console.MarkupLineInterpolated($"Apply it:               azcfg push --in {quoted}");
        return 0;
    }

    /// <summary>Counts of the rows by status as the file says (for the reader of the file), e.g. <c>5 change(s): 3 ready, 2 need a value</c>.</summary>
    public static string Summary(PlanFile file)
    {
        var parts = file.Changes
            .Where(r => r.Status is not null)
            .GroupBy(r => r.Status!.Value)
            .OrderBy(g => g.Key)
            .Select(g => $"{g.Count()} {StatusWord(g.Key)}");
        var counts = string.Join(", ", parts);
        return $"{file.Changes.Count} change(s)" + (counts.Length == 0 ? string.Empty : ": " + counts);
    }

    internal static string StatusWord(PlanStatus status) => status switch
    {
        PlanStatus.Ready => "ready",
        PlanStatus.RequiresInput => "need a value",
        PlanStatus.Blocked => "blocked",
        _ => "no change",
    };

    internal static string Quote(string path) => path.Contains(' ', StringComparison.Ordinal) ? $"\"{path}\"" : path;
}
