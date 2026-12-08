using AzCfg.Core.Abstractions;
using AzCfg.Core.Model;

namespace AzCfg.Ui.Tests.Features.Browse.Fakes;

/// <summary>Returns <see cref="Text"/> for every file and records each read by file name.</summary>
internal sealed class FakeLocalFileText : ILocalFileText
{
    public LocalFileText Text { get; set; } = new("{}", [], new LocalFileStamp("secrets.json", "h"));

    public List<string> Reads { get; } = [];

    public Task<LocalFileText> ReadAsync(LocalTargetBinding file, ProjectBinding binding, CancellationToken ct)
    {
        Reads.Add(file.ResolvedFileName);
        return Task.FromResult(Text);
    }

    public Task<SecretString?> RevealAsync(LocalTargetBinding file, string key, CancellationToken ct) => Task.FromResult<SecretString?>(null);
}
