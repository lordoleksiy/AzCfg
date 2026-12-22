using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Tests;

/// <summary>Every <c>azcfg</c> command and flag named in <c>skills/azcfg/SKILL.md</c> must exist in the real command tree.</summary>
public sealed partial class AgentSkillTests
{
    private sealed record CommandModel(string Path, HashSet<string> Options, bool IsBranch);

    [Fact]
    public void Skill_names_only_commands_and_flags_that_exist()
    {
        var model = LoadCommandTree();
        var problems = SkillText.SelectMany(block => Check(model, block)).Distinct().ToList();
        Assert.True(problems.Count == 0, "SKILL.md names things the CLI does not have:\n" + string.Join('\n', problems));
    }

    [Fact]
    public void Skill_names_at_least_the_core_commands()
    {
        var all = string.Join('\n', SkillText);
        foreach (var command in new[] { "azcfg status", "azcfg diff", "azcfg pull", "azcfg plan", "azcfg push", "--project", "--json" })
        {
            Assert.Contains(command, all);
        }
    }

    [Theory]
    [InlineData("azcfg frobnicate --json")]
    [InlineData("azcfg push --no-such-flag")]
    [InlineData("azcfg ignore explode foo")]
    [InlineData("azcfg config nuke KEY")]
    [InlineData("--invented")]
    public void Checker_rejects_an_invented_command_or_flag(string snippet) =>
        Assert.NotEmpty(Check(LoadCommandTree(), snippet));

    [Theory]
    [InlineData("azcfg push --key \"Db:*\" --json --yes")]
    [InlineData("azcfg ignore add \"Logging:*\" --json")]
    [InlineData("azcfg config set project.service orders")]
    [InlineData("azcfg diff dev stage --project src/Orders.Api --json")]
    [InlineData("--missing")]
    public void Checker_accepts_real_commands_and_flags(string snippet) =>
        Assert.Empty(Check(LoadCommandTree(), snippet));

    private static IEnumerable<string> Check(IReadOnlyList<CommandModel> model, string block)
    {
        var allOptions = model.SelectMany(c => c.Options).ToHashSet();
        foreach (var line in block.Split('\n'))
        {
            var text = line.Trim().TrimStart('$', ' ');
            if (text.StartsWith("azcfg ", StringComparison.Ordinal) || text == "azcfg")
            {
                var tokens = Tokenize(text.Split('#')[0]).Skip(1).ToList();
                var command = Resolve(model, tokens, out var used);
                if (command is null)
                {
                    yield return $"unknown command: {text}";
                    continue;
                }

                foreach (var flag in tokens.Skip(used).Where(IsLongFlag).Select(FlagName))
                {
                    if (!command.Options.Contains(flag))
                    {
                        yield return $"unknown flag {flag} for '{command.Path}': {text}";
                    }
                }
            }
            else if (IsLongFlag(text) && !allOptions.Contains(FlagName(text)))
            {
                yield return $"unknown flag {FlagName(text)}";
            }
        }
    }

    private static CommandModel? Resolve(IReadOnlyList<CommandModel> model, List<string> tokens, out int used)
    {
        used = 0;
        if (tokens.Count == 0 || tokens[0].StartsWith('-'))
        {
            return model.FirstOrDefault(c => c.Path == "");
        }

        var first = model.FirstOrDefault(c => c.Path == tokens[0]);
        if (first is null)
        {
            return null;
        }

        used = 1;
        if (!first.IsBranch)
        {
            return first;
        }

        var sub = tokens.Count > 1 ? model.FirstOrDefault(c => c.Path == tokens[0] + " " + tokens[1]) : null;
        if (sub is null)
        {
            return tokens.Count > 1 && !tokens[1].StartsWith('-') ? null : first;
        }

        used = 2;
        return sub;
    }

    private static bool IsLongFlag(string token) => token.Length > 2 && token.StartsWith("--", StringComparison.Ordinal) && char.IsLetter(token[2]);

    private static string FlagName(string token) => new(token.TakeWhile(c => c == '-' || char.IsLetterOrDigit(c)).ToArray());

    private static IEnumerable<string> Tokenize(string line) =>
        TokenPattern().Matches(line).Select(m => m.Value.Trim('"', '\''));

    [GeneratedRegex("\"[^\"]*\"|'[^']*'|\\S+")]
    private static partial Regex TokenPattern();

    /// <summary>Fenced code blocks and inline code spans of SKILL.md, one entry per line or span.</summary>
    private static IEnumerable<string> SkillText
    {
        get
        {
            var text = File.ReadAllText(Path.Combine(RepoRoot(), "skills", "azcfg", "SKILL.md"));
            var fenced = Regex.Matches(text, "```.*?\n(.*?)```", RegexOptions.Singleline).Select(m => m.Groups[1].Value);
            var rest = Regex.Replace(text, "```.*?```", string.Empty, RegexOptions.Singleline);
            var inline = Regex.Matches(rest, "`([^`\n]+)`").Select(m => m.Groups[1].Value);
            return fenced.Concat(inline);
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AzCfg.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("AzCfg.slnx not found above the test output.");
    }

    /// <summary>The real command tree (<see cref="CliApp.Configure"/>) read back through Spectre's own model dump.</summary>
    private static List<CommandModel> LoadCommandTree()
    {
        var writer = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(writer), Ansi = AnsiSupport.No, ColorSystem = ColorSystemSupport.NoColors });
        console.Profile.Width = 100_000;
        var app = new CommandApp(new TypeRegistrar(new ServiceCollection()));
        app.Configure(c =>
        {
            CliApp.Configure(c);
            c.ConfigureConsole(console);
        });
        Assert.Equal(0, app.Run(["cli", "xmldoc"]));

        var root = XDocument.Parse(writer.ToString()).Root!;
        var list = new List<CommandModel> { new("", Options(root.Element("Parameters")), false) };
        void Walk(XElement parent, string prefix)
        {
            foreach (var command in parent.Elements("Command"))
            {
                var path = (prefix + " " + (string)command.Attribute("Name")!).Trim();
                var inherited = list.FirstOrDefault(c => c.Path == prefix)?.Options ?? [];
                var own = Options(command.Element("Parameters"));
                var children = command.Elements("Command").Any();
                list.Add(new CommandModel(path, [.. own, .. inherited], children));
                Walk(command, path);
            }
        }

        Walk(root, string.Empty);
        return list;
    }

    private static HashSet<string> Options(XElement? parameters) =>
    [
        "--help",
        .. (parameters?.Elements("Option") ?? [])
            .Select(o => (string?)o.Attribute("Long"))
            .Where(l => !string.IsNullOrEmpty(l))
            .Select(l => "--" + l),
    ];
}
