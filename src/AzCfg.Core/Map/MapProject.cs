namespace AzCfg.Core.Map;

/// <summary>The local project bound to a service: the binding's key and the <c>.csproj</c> path.</summary>
public sealed record MapProject(string RepoPath, string ProjectPath);
