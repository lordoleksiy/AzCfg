using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Ui.Application.Configuration;

namespace AzCfg.Ui.Tests.Features.Compare.Fakes;

/// <summary>Records every call; answers with <see cref="Rows"/> and the JSON texts, or throws <see cref="Failure"/>.</summary>
internal sealed class FakeCompareService : ICompareService
{
    public List<(CompareSide Left, CompareSide Right)> Calls { get; } = [];

    public IReadOnlyList<CompareRow> Rows { get; set; } = [];

    public int IgnoredCount { get; set; }

    public string LeftJson { get; set; } = "{}";

    public string RightJson { get; set; } = "{}";

    public Exception? Failure { get; set; }

    /// <summary>The options of every call made with them (<see cref="CompareOptions.SecretValues"/>).</summary>
    public List<CompareOptions> Options { get; } = [];

    /// <summary>The rows answered when the secret values were asked for; <see cref="Rows"/> when null.</summary>
    public IReadOnlyList<CompareRow>? SecretValueRows { get; set; }

    public Task<ComparisonView> CompareAsync(ProjectBinding binding, CompareSide left, CompareSide right, CancellationToken ct)
    {
        Calls.Add((left, right));
        return Failure is { } failure
            ? Task.FromException<ComparisonView>(failure)
            : Task.FromResult(new ComparisonView(binding, left, right, Rows, IgnoredCount, LeftJson, RightJson, DateTimeOffset.UnixEpoch));
    }

    public Task<ComparisonView> CompareAsync(ProjectBinding binding, CompareSide left, CompareSide right, CompareOptions options, CancellationToken ct)
    {
        Options.Add(options);
        Calls.Add((left, right));
        if (Failure is { } failure)
        {
            return Task.FromException<ComparisonView>(failure);
        }

        var values = options.SecretValues && left is CompareSide.Environment && right is CompareSide.Environment;
        return Task.FromResult(new ComparisonView(binding, left, right, values ? SecretValueRows ?? Rows : Rows, IgnoredCount, LeftJson, RightJson, DateTimeOffset.UnixEpoch)
        {
            SecretValuesCompared = values,
        });
    }
}
