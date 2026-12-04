using AzCfg.Ui.Features.Browse;

namespace AzCfg.Ui.Tests.Features.Browse.Fakes;

internal sealed class FakeFileOpener : IFileOpener
{
    public List<string> Opened { get; } = [];

    public bool Open(string path)
    {
        Opened.Add(path);
        return true;
    }
}
