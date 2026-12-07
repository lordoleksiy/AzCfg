using AzCfg.Core.Model;

namespace AzCfg.Core.Abstractions;

/// <summary>
/// Reads a local file of the project file set as text for the read-only File lens (ADR 0021 D2). Secret values are masked inside
/// the implementation, before the text leaves it (ADR 0011 AD-6 rule 7); comments, order and unmanaged keys are kept as they are.
/// </summary>
public interface ILocalFileText
{
    /// <summary>The text of <paramref name="file"/>, masked by <c>LocalSecrecy.IsMaskedInText</c> against <paramref name="binding"/>.</summary>
    Task<LocalFileText> ReadAsync(LocalTargetBinding file, ProjectBinding binding, CancellationToken ct);
}
