using System.Collections.Concurrent;
using AzCfg.Ui.Demo;

namespace AzCfg.Ui.Tests.Demo;

/// <summary>
/// Concurrent demo runs in the same second (the test suite starts many) reserve and delete folders of the same per-second name:
/// <see cref="DemoLocation.Reserve"/> must never throw nor hand out a folder another run is deleting.
/// </summary>
public sealed class DemoLocationReserveTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "azcfg-reserve-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_base))
        {
            Directory.Delete(_base, recursive: true);
        }
    }

    [Fact]
    public async Task Reserve_ConcurrentRunsDeletingTheSameName_NeverThrowsNorLosesFiles()
    {
        var now = DateTimeOffset.Now;
        var errors = new ConcurrentBag<string>();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                try
                {
                    var location = DemoLocation.Reserve(_base, now);
                    Directory.CreateDirectory(location.Workspace);
                    var file = Path.Combine(location.Workspace, "appsettings.json");
                    File.WriteAllText(file, "{}");
                    if (File.ReadAllText(file) != "{}")
                    {
                        errors.Add("file changed");
                    }

                    DemoApp.DeleteReserved(location.Root);
                }
                catch (Exception ex)
                {
                    errors.Add($"{ex.GetType().Name}: {ex.Message}");
                }
            }
        })));

        Assert.Empty(errors);
    }
}
