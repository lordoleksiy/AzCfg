namespace AzCfg.Ui.Application.Workspace;

/// <summary>An opened folder; <see cref="LastProject"/> is the .csproj path of the project last selected in it (1.4.1), if any.</summary>
public sealed record WorkspaceEntry(string RootPath, string DisplayName, DateTimeOffset LastOpened, bool Pinned, string? LastProject = null);
