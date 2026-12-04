namespace AzCfg.Core.Model;

/// <summary>
/// What a local file looked like when it was read (ADR 0019): the file name only (never a path) and a SHA-256 hex of its bytes,
/// <c>null</c> when the file does not exist. A write that carries the stamp it read is refused when the file changed since.
/// </summary>
public sealed record LocalFileStamp(string FileName, string? Hash);
