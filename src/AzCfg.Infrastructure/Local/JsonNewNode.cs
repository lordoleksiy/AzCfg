using AzCfg.Core.Model;

namespace AzCfg.Infrastructure.Local;

/// <summary>
/// Keys a patch adds under one existing container (<see cref="JsonPatcher"/>): a leaf (<see cref="Value"/>) or an object of
/// new children in the order the patch names them (segment names compared ignoring case, as configuration does).
/// </summary>
internal sealed class JsonNewNode
{
    private readonly List<(string Name, JsonNewNode Node)> _children = [];

    public LocalValue? Value { get; private set; }

    public IReadOnlyList<(string Name, JsonNewNode Node)> Children => _children;

    /// <summary>Adds <paramref name="value"/> at <paramref name="segments"/>[<paramref name="from"/>..] below this node.</summary>
    public void Add(IReadOnlyList<string> segments, int from, LocalValue value)
    {
        var node = this;
        for (var i = from; i < segments.Count; i++)
        {
            if (node.Value is not null)
            {
                throw Conflict(value.Key);
            }

            var index = node._children.FindIndex(c => c.Name.Equals(segments[i], StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                node._children.Add((segments[i], new JsonNewNode()));
                index = node._children.Count - 1;
            }

            node = node._children[index].Node;
        }

        if (node.Value is not null || node._children.Count > 0)
        {
            throw Conflict(value.Key);
        }

        node.Value = value;
    }

    private static InvalidOperationException Conflict(string key) =>
        new($"Key '{key}' conflicts with another key of the patch: a key cannot be both a value and a parent of other keys.");
}
