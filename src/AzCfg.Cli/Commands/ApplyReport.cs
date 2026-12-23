using AzCfg.Core.Sync;
using Spectre.Console;

namespace AzCfg.Cli.Commands;

/// <summary>Prints the result of an apply: the record with <c>--json</c>, else the message and every failed key. Returns the exit code (1 when a key failed).</summary>
public static class ApplyReport
{
    public static int Write(IAnsiConsole console, bool json, ApplyResult result, string message)
    {
        if (json)
        {
            console.Profile.Out.Writer.WriteLine(CliJson.Serialize(result));
        }
        else
        {
            console.MarkupLine(message);
            result.Failed.ToList().ForEach(k => console.MarkupLineInterpolated($"[red]Failed:[/] {k}"));
        }

        return result.Failed.Count > 0 ? 1 : 0;
    }
}
