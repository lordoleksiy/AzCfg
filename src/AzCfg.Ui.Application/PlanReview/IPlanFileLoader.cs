namespace AzCfg.Ui.Application.PlanReview;

/// <summary>Reads a plan file (untrusted input) and finds the project bound to its service.</summary>
public interface IPlanFileLoader
{
    /// <summary>
    /// Never throws for a bad file: <see cref="PlanFileLoad.Error"/> says why. <paramref name="preferPath"/> (the path of the launch) picks
    /// among several projects bound to the service.
    /// </summary>
    Task<PlanFileLoad> LoadAsync(string path, string? preferPath, CancellationToken ct);
}
