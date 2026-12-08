using AzCfg.Core.Model;

namespace AzCfg.Infrastructure.Local;

/// <summary>Where a JSON local target keeps its file, for reading it as text (ADR 0021 D2, File lens).</summary>
internal interface ILocalFileLocator
{
    /// <summary>
    /// The file to read (<c>null</c> when there is none yet), the file name for its stamp, and the section that holds the keys
    /// (<c>null</c> = the document root).
    /// </summary>
    (string? ReadPath, string FileName, string? Section) Locate(LocalTargetBinding target);
}
