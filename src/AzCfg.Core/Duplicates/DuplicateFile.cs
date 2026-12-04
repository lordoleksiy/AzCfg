using AzCfg.Core.Model;

namespace AzCfg.Core.Duplicates;

/// <summary>An existing file of the project file set as read, input of <see cref="DuplicateDetector.Find"/>. Values print as <c>***</c>.</summary>
public sealed record DuplicateFile(LocalTargetBinding Target, IReadOnlyList<LocalValue> Values);
