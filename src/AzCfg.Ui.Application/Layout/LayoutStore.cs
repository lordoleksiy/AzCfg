using System.Text.Json;

namespace AzCfg.Ui.Application.Layout;

/// <summary><see cref="ILayoutStore"/> backed by <c>&lt;root&gt;/ui/layout.json</c> (atomic write, like <c>workspaces.json</c>).</summary>
public sealed class LayoutStore(string root) : ILayoutStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _file = Path.Combine(root, "ui", "layout.json");

    public async Task<UiLayout> LoadAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            return await ReadAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task UpdateAsync(Func<UiLayout, UiLayout> change, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(change);
        await _gate.WaitAsync(ct);
        try
        {
            var layout = change(await ReadAsync(ct));
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = $"{_file}.{Guid.NewGuid():N}.tmp";
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(layout, Options), ct);
            File.Move(temp, _file, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<UiLayout> ReadAsync(CancellationToken ct)
    {
        if (!File.Exists(_file))
        {
            return UiLayout.Empty;
        }

        try
        {
            await using var stream = File.OpenRead(_file);
            var layout = await JsonSerializer.DeserializeAsync<UiLayout>(stream, Options, ct);
            return layout is null
                ? UiLayout.Empty
                : layout with
                {
                    Grids = layout.Grids ?? UiLayout.Empty.Grids,
                    Explorer = layout.Explorer ?? UiLayout.Empty.Explorer,
                };
        }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException)
        {
            return UiLayout.Empty;
        }
    }
}
