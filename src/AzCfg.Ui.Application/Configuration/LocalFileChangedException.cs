namespace AzCfg.Ui.Application.Configuration;

/// <summary>A local write was refused because the file changed outside azcfg since it was read; names the file only, never a path or a value.</summary>
public sealed class LocalFileChangedException(string fileName)
    : InvalidOperationException($"{fileName} was changed outside azcfg.")
{
    public string FileName { get; } = fileName;
}
