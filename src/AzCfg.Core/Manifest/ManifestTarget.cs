namespace AzCfg.Core.Manifest;

/// <summary>
/// A local target in the manifest: <see cref="Target"/> is a <c>config project.*</c> target name (<c>user-secrets</c>,
/// <c>appsettings-local</c>, <c>local-settings</c>, <c>appsettings</c>); <see cref="Project"/> is the <c>.csproj</c> (or its folder)
/// relative to the manifest folder. <see cref="File"/> is the optional bare file name of an <c>appsettings</c> /
/// <c>appsettings-local</c> target (ADR 0017 D1, JSON field <c>file</c>); <c>null</c> = the kind's default file.
/// </summary>
public sealed record ManifestTarget(string Target, string Project, string? File = null);
