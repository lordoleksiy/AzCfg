using Spectre.Console;

namespace AzCfg.Cli.Commands;

/// <summary>A one-line warning that is not part of a result: <c>Warning:</c> on the console, or on stderr with <c>--json</c> so stdout stays one JSON document.</summary>
public static class CliWarning
{
    public static void Write(IAnsiConsole console, bool json, string message)
    {
        if (json)
        {
            Console.Error.WriteLine($"Warning: {message}");
        }
        else
        {
            console.MarkupLineInterpolated($"[yellow]Warning:[/] {message}");
        }
    }
}
