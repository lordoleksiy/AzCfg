using System.Security;
using System.Text;

namespace AzCfg.Cli.Shortcuts;

/// <summary>The text of the Linux and macOS shortcut files, as pure functions (ADR 0023 D10). Paths are quoted, never concatenated into a shell line unquoted.</summary>
public static class ShortcutContent
{
    public const string BundleId = "dev.azcfg.ui";

    public const string BundleExecutable = "AzCfg";

    /// <summary>The script inside the bundle that Terminal runs.</summary>
    public const string TerminalScript = "azcfg-ui.command";

    /// <summary>The <c>.desktop</c> entry: a terminal application, because the host is a console process that Ctrl+C stops.</summary>
    public static string DesktopEntry(string target) =>
        string.Join('\n',
            "[Desktop Entry]",
            "Type=Application",
            "Name=AzCfg",
            "Comment=Local manager for Azure App Configuration and Key Vault",
            $"Exec={ExecArgument(target)} ui",
            $"TryExec={EscapeString(target)}",
            "Terminal=true",
            "Categories=Development;",
            string.Empty);

    /// <summary>
    /// One <c>Exec</c> argument per the desktop entry specification: double quotes, with <c>"</c>, backtick, <c>$</c> and <c>\</c> escaped
    /// (a backslash needs four in the file, because the string escape applies first) and <c>%</c> doubled.
    /// </summary>
    public static string ExecArgument(string argument)
    {
        RejectLineBreaks(argument);
        var sb = new StringBuilder("\"");
        foreach (var c in argument)
        {
            sb.Append(c switch
            {
                '\\' => "\\\\\\\\",
                '"' => "\\\"",
                '`' => "\\`",
                '$' => "\\$",
                '%' => "%%",
                _ => c.ToString(),
            });
        }

        return sb.Append('"').ToString();
    }

    /// <summary>A plain <c>string</c> value (such as <c>TryExec</c>): only the backslash needs an escape.</summary>
    private static string EscapeString(string value)
    {
        RejectLineBreaks(value);
        return value.Replace("\\", "\\\\", StringComparison.Ordinal);
    }

    public static string InfoPlist() =>
        $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>CFBundleName</key>
            <string>AzCfg</string>
            <key>CFBundleDisplayName</key>
            <string>AzCfg</string>
            <key>CFBundleIdentifier</key>
            <string>{SecurityElement.Escape(BundleId)}</string>
            <key>CFBundleExecutable</key>
            <string>{SecurityElement.Escape(BundleExecutable)}</string>
            <key>CFBundlePackageType</key>
            <string>APPL</string>
            <key>CFBundleVersion</key>
            <string>1</string>
            <key>CFBundleShortVersionString</key>
            <string>1.0</string>
        </dict>
        </plist>

        """.ReplaceLineEndings("\n");

    /// <summary>
    /// The bundle's executable: opens <see cref="TerminalScript"/> in Terminal, because the host is a console process that Ctrl+C stops;
    /// started directly by Finder it would run without a window.
    /// </summary>
    public static string MacLauncher() => $"#!/bin/sh\nexec /usr/bin/open -a Terminal \"$(dirname \"$0\")/{TerminalScript}\"\n";

    /// <summary>What Terminal runs: a POSIX shell script that replaces itself with the tool; the path is single-quoted.</summary>
    public static string MacTerminalScript(string target)
    {
        RejectLineBreaks(target);
        return $"#!/bin/sh\nexec {SingleQuote(target)} ui\n";
    }

    public static string SingleQuote(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    private static void RejectLineBreaks(string value)
    {
        if (value.Contains('\n') || value.Contains('\r'))
        {
            throw new InvalidOperationException("The tool path contains a line break and cannot be used in a shortcut.");
        }
    }
}
