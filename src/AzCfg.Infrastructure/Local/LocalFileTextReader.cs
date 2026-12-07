using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AzCfg.Core.Abstractions;
using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Core.Security;

namespace AzCfg.Infrastructure.Local;

/// <summary>
/// <see cref="ILocalFileText"/> over <see cref="JsonSyntaxParser"/> (ADR 0021 D2): the file's real text with every value that
/// <see cref="LocalSecrecy.IsMaskedInText"/> marks, and every <c>"value"</c> of a <c>{ "@kv": … }</c> object, replaced by
/// <c>"***"</c> before the text leaves this class. Keys of the target's section get a <see cref="LocalValueSpan"/>; values outside it
/// (other sections of <c>local.settings.json</c>) are masked by the same rule under their full path and get no span.
/// </summary>
public sealed class LocalFileTextReader(IEnumerable<ILocalTarget> targets) : ILocalFileText
{
    private const string Mask = "\"***\"";
    private const string KvProperty = "@kv";
    private const string KvValue = "value";
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IReadOnlyList<ILocalTarget> _targets = [.. targets];

    public async Task<LocalFileText> ReadAsync(LocalTargetBinding file, ProjectBinding binding, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(binding);

        var (bytes, fileName, section) = await LoadAsync(file, ct);
        if (bytes is null)
        {
            return new LocalFileText("", [], new LocalFileStamp(fileName, null));
        }

        var stamp = new LocalFileStamp(fileName, Convert.ToHexString(SHA256.HashData(bytes)));
        var body = WithoutBom(bytes);

        JsonSyntaxNode root;
        try
        {
            root = JsonSyntaxParser.Parse(body);
        }
        catch (InvalidDataException ex)
        {
            var couldMask = file.Kind == LocalTargetKind.UserSecrets || file == binding.SecretsTarget;
            return new LocalFileText(couldMask ? null : Utf8.GetString(body), [], stamp, $"{fileName} cannot be shown: {ex.Message}.");
        }

        var masks = new List<(int Start, int End)>();
        var found = new List<(string Key, int Start, int End, bool Masked)>();
        foreach (var leaf in Leaves(root, section))
        {
            if (leaf.KvValue is { } kvValue)
            {
                masks.Add((kvValue.Start, kvValue.End));
            }

            var masked = leaf.KvValue is not null || (leaf.Node.IsContainer is false && LocalSecrecy.IsMaskedInText(leaf.Key, file, binding));
            if (masked && leaf.KvValue is null)
            {
                masks.Add((leaf.Node.Start, leaf.Node.End));
            }

            if (leaf.InSection)
            {
                found.Add((leaf.Key, leaf.Node.Start, leaf.Node.End, masked));
            }
        }

        masks.Sort((a, b) => a.Start.CompareTo(b.Start));
        var text = Render(body, masks);
        var spans = found.Select(s =>
        {
            var start = CharIndex(body, masks, s.Start);
            return new LocalValueSpan(s.Key, start, CharIndex(body, masks, s.End) - start, LineOf(text, start), s.Masked);
        }).ToList();
        return new LocalFileText(text, spans, stamp);
    }

    public async Task<SecretString?> RevealAsync(LocalTargetBinding file, string key, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentException.ThrowIfNullOrEmpty(key);

        var (bytes, _, section) = await LoadAsync(file, ct);
        if (bytes is null)
        {
            return null;
        }

        JsonSyntaxNode root;
        try
        {
            root = JsonSyntaxParser.Parse(WithoutBom(bytes));
        }
        catch (InvalidDataException)
        {
            return null;
        }

        var leaf = Leaves(root, section).FirstOrDefault(l => l.InSection && string.Equals(l.Key, key, StringComparison.OrdinalIgnoreCase));
        return leaf.Key is null ? null
            : leaf.KvValue is { } kv ? new SecretString(kv.Text ?? "")
            : leaf.Node.IsContainer || leaf.Node.Text is null ? null
            : new SecretString(leaf.Node.Text);
    }

    /// <summary>
    /// The file's bytes (<c>null</c> = missing), its stamp name and section. A target that keeps no file (the in-memory demo
    /// target) is rendered from its values as nested JSON, so the lens still shows it, masked by the same rule.
    /// </summary>
    private async Task<(byte[]? Bytes, string FileName, string? Section)> LoadAsync(LocalTargetBinding file, CancellationToken ct)
    {
        var target = _targets.FirstOrDefault(t => t.Kind == file.Kind)
            ?? throw new InvalidOperationException($"No local target for {file.Kind}.");
        if (target is not ILocalFileLocator locator)
        {
            var values = await target.ReadAsync(file, ct);
            return (Utf8.GetBytes(JsonProjection.ToNestedJsonText(values)), file.ResolvedFileName, null);
        }

        var (path, fileName, section) = locator.Locate(file);
        return (path is not null && File.Exists(path) ? await File.ReadAllBytesAsync(path, ct) : null, fileName, section);
    }

    private static byte[] WithoutBom(byte[] bytes) =>
        bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? bytes[3..] : bytes;

    /// <summary>
    /// Scalars (and <c>@kv</c> objects) in file order with their configuration key; <c>InSection</c> = under the target's section
    /// (the whole document when <paramref name="section"/> is <c>null</c>), the key then relative to it.
    /// </summary>
    private static IEnumerable<(string Key, JsonSyntaxNode Node, JsonSyntaxNode? KvValue, bool InSection)> Leaves(JsonSyntaxNode root, string? section)
    {
        if (section is null)
        {
            return Visit(root, "", true);
        }

        return root.Items.SelectMany(item => string.Equals(item.Name, section, StringComparison.OrdinalIgnoreCase) && item.Value.IsContainer
            ? Visit(item.Value, "", true)
            : Visit(item.Value, Segment(item, 0), false));
    }

    private static IEnumerable<(string Key, JsonSyntaxNode Node, JsonSyntaxNode? KvValue, bool InSection)> Visit(JsonSyntaxNode node, string key, bool inSection)
    {
        if (!node.IsContainer)
        {
            yield return (key, node, null, inSection);
            yield break;
        }

        if (!node.IsArray && node.Items.Any(i => i.Name == KvProperty))
        {
            var value = node.Items.FirstOrDefault(i => string.Equals(i.Name, KvValue, StringComparison.OrdinalIgnoreCase))?.Value;
            if (value is not null)
            {
                yield return (key, node, value, inSection);
            }
            else
            {
                yield return (key, node, null, inSection);
            }

            yield break;
        }

        for (var i = 0; i < node.Items.Count; i++)
        {
            var segment = Segment(node.Items[i], i);
            foreach (var leaf in Visit(node.Items[i].Value, key.Length == 0 ? segment : key + ":" + segment, inSection))
            {
                yield return leaf;
            }
        }
    }

    private static string Segment(JsonSyntaxItem item, int index) => item.Name ?? index.ToString(CultureInfo.InvariantCulture);

    private static string Render(byte[] body, List<(int Start, int End)> masks)
    {
        var text = new StringBuilder(body.Length);
        var position = 0;
        foreach (var (start, end) in masks)
        {
            text.Append(Utf8.GetString(body, position, start - position)).Append(Mask);
            position = end;
        }

        return text.Append(Utf8.GetString(body, position, body.Length - position)).ToString();
    }

    /// <summary>The char offset in the rendered text of byte <paramref name="offset"/> of <paramref name="body"/>, which is never inside a mask.</summary>
    private static int CharIndex(byte[] body, List<(int Start, int End)> masks, int offset)
    {
        var chars = 0;
        var position = 0;
        foreach (var (start, end) in masks)
        {
            if (end > offset)
            {
                break;
            }

            chars += Utf8.GetCharCount(body, position, start - position) + Mask.Length;
            position = end;
        }

        return chars + Utf8.GetCharCount(body, position, offset - position);
    }

    private static int LineOf(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;
}
