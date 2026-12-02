using System.Xml;
using System.Xml.Linq;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;

namespace AzCfg.Infrastructure.Local;

/// <summary>
/// Finds .NET projects by searching for <c>*.csproj</c> files under a repository path, never descending into
/// <c>bin</c>, <c>obj</c>, <c>node_modules</c>, <c>.git</c>, <c>.vs</c>, <c>.idea</c> and other dot-folders.
/// </summary>
public sealed class CsprojDetector : IProjectDetector
{
    public Task<IReadOnlyList<ProjectInfo>> DetectAsync(string repoPath, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoPath);

        var projects = new List<ProjectInfo>();

        foreach (var csprojPath in FindCsprojFiles(repoPath))
        {
            ct.ThrowIfCancellationRequested();
            projects.Add(ParseProject(repoPath, csprojPath));
        }

        projects.Sort((a, b) => string.CompareOrdinal(a.CsprojPath, b.CsprojPath));

        return Task.FromResult<IReadOnlyList<ProjectInfo>>(projects);
    }

    private static IEnumerable<string> FindCsprojFiles(string repoPath)
    {
        if (!Directory.Exists(repoPath))
        {
            yield break;
        }

        var pending = new Stack<string>();
        pending.Push(repoPath);

        while (pending.Count > 0)
        {
            var dir = pending.Pop();

            foreach (var file in Directory.EnumerateFiles(dir, "*.csproj"))
            {
                yield return file;
            }

            foreach (var subDir in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(subDir);
                if (IsSkippedDirectory(name))
                {
                    continue;
                }

                pending.Push(subDir);
            }
        }
    }

    internal static bool IsSkippedDirectory(string directoryName) =>
        directoryName.StartsWith('.')
        || string.Equals(directoryName, "bin", StringComparison.OrdinalIgnoreCase)
        || string.Equals(directoryName, "obj", StringComparison.OrdinalIgnoreCase)
        || string.Equals(directoryName, "node_modules", StringComparison.OrdinalIgnoreCase);

    private static ProjectInfo ParseProject(string repoPath, string csprojPath)
    {
        var project = XDocument.Load(csprojPath).Root;

        // Old-style (non-SDK) csproj files declare an MSBuild xmlns, so element names must be
        // matched by LocalName rather than by an exact (namespace-qualified) XName.
        var userSecretsId = project?.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "UserSecretsId")?.Value.Trim();
        var kind = project is null ? ProjectKind.Library : DetectKind(project, DirectoryBuildProps(repoPath, csprojPath));

        return new ProjectInfo(
            RepoPath: repoPath,
            CsprojPath: csprojPath,
            Name: Path.GetFileNameWithoutExtension(csprojPath),
            IsAzureFunctions: kind == ProjectKind.Functions,
            UserSecretsId: string.IsNullOrEmpty(userSecretsId) ? null : userSecretsId,
            IsLibrary: kind == ProjectKind.Library)
        {
            Kind = kind,
        };
    }

    /// <summary>
    /// Elements of every readable <c>Directory.Build.props</c> from the project's folder up to the repository root (inclusive); only
    /// their Functions signals are used. Lenient on purpose: MSBuild imports the nearest one, which usually imports its parents.
    /// </summary>
    private static List<XElement> DirectoryBuildProps(string repoPath, string csprojPath)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoPath));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        List<XElement> elements = [];
        for (var dir = Path.GetDirectoryName(Path.GetFullPath(csprojPath)); dir is not null; dir = Path.GetDirectoryName(dir))
        {
            var props = Path.Combine(dir, "Directory.Build.props");
            if (File.Exists(props))
            {
                try
                {
                    elements.AddRange(XDocument.Load(props).Descendants());
                }
                catch (XmlException)
                {
                    // An unreadable props file adds no signals.
                }
            }

            if (string.Equals(Path.TrimEndingDirectorySeparator(dir), root, comparison))
            {
                break;
            }
        }

        return elements;
    }

    /// <summary>
    /// ADR 0017 D7: test projects are libraries; Functions = <c>AzureFunctionsVersion</c> (also from <c>Directory.Build.props</c>) or a Functions SDK package (isolated
    /// <c>Microsoft.Azure.Functions.Worker.Sdk</c>, in-process <c>Microsoft.NET.Sdk.Functions</c>); Web = <c>Microsoft.NET.Sdk.Web</c>;
    /// any other application (worker SDK, <c>OutputType</c> Exe/WinExe) = Worker; else Library.
    /// </summary>
    private static ProjectKind DetectKind(XElement project, List<XElement> imported)
    {
        var elements = project.Descendants().ToList();

        var isTestProject = elements.Any(e => e.Name.LocalName == "IsTestProject"
                && string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase))
            || HasPackage(elements, "Microsoft.NET.Test.Sdk");
        if (isTestProject)
        {
            return ProjectKind.Library;
        }

        if (IsFunctions(elements) || IsFunctions(imported))
        {
            return ProjectKind.Functions;
        }

        var sdks = new List<string?> { (string?)project.Attribute("Sdk") };
        sdks.AddRange(elements.Where(e => e.Name.LocalName == "Sdk").Select(e => (string?)e.Attribute("Name")));
        var names = sdks.SelectMany(SdkNames).ToList();
        if (names.Contains("Microsoft.NET.Sdk.Web", StringComparer.OrdinalIgnoreCase))
        {
            return ProjectKind.Web;
        }

        var outputType = elements.FirstOrDefault(e => e.Name.LocalName == "OutputType")?.Value.Trim();
        var isExe = string.Equals(outputType, "Exe", StringComparison.OrdinalIgnoreCase)
            || string.Equals(outputType, "WinExe", StringComparison.OrdinalIgnoreCase);

        return isExe || names.Contains("Microsoft.NET.Sdk.Worker", StringComparer.OrdinalIgnoreCase) ? ProjectKind.Worker : ProjectKind.Library;
    }

    private static bool IsFunctions(List<XElement> elements) =>
        elements.Any(e => e.Name.LocalName == "AzureFunctionsVersion")
        || HasPackage(elements, "Microsoft.Azure.Functions.Worker.Sdk")
        || HasPackage(elements, "Microsoft.NET.Sdk.Functions");

    private static bool HasPackage(List<XElement> elements, string package) =>
        elements.Any(e => e.Name.LocalName == "PackageReference"
            && string.Equals((string?)e.Attribute("Include"), package, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> SdkNames(string? sdkAttribute) =>
        sdkAttribute is null
            ? []
            : sdkAttribute.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(sdk => sdk.Split('/')[0]);
}
