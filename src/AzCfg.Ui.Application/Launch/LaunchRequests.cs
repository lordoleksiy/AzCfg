using System.Security.Cryptography;

namespace AzCfg.Ui.Application.Launch;

/// <summary>
/// Pending launch requests of the host (singleton, 1.4.1): the first launch and every later <c>azcfg ui</c> that reused this host
/// add one, and the browser tab it opens takes it once by its random id (the path never travels in a URL). Only the newest
/// <see cref="Capacity"/> requests are kept.
/// </summary>
public sealed class LaunchRequests
{
    public const int Capacity = 16;

    private readonly Lock _gate = new();
    private readonly List<(string Id, LaunchRequest Request)> _pending = [];

    public string Add(LaunchRequest request)
    {
        var id = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        lock (_gate)
        {
            _pending.Add((id, request));
            if (_pending.Count > Capacity)
            {
                _pending.RemoveAt(0);
            }
        }

        return id;
    }

    /// <summary>The request with <paramref name="id"/>, removed; <c>null</c> when unknown or already taken.</summary>
    public LaunchRequest? Take(string? id)
    {
        lock (_gate)
        {
            var index = _pending.FindIndex(p => p.Id == id);
            if (index < 0)
            {
                return null;
            }

            var request = _pending[index].Request;
            _pending.RemoveAt(index);
            return request;
        }
    }
}
