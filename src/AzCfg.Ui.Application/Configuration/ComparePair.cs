using AzCfg.Core.Sync;

namespace AzCfg.Ui.Application.Configuration;

/// <summary>Whether two compared sides are two environments of App Configuration, which a transfer plan and a comparison of secret values need.</summary>
public static class ComparePair
{
    /// <summary>Why the sides do not fit (one sentence for the person); <c>null</c> when they do.</summary>
    public static string? Refusal(CompareSide left, CompareSide right) => (left, right) switch
    {
        (CompareSide.Local, _) or (_, CompareSide.Local) => "Needs two environments; Local is not one.",
        (CompareSide.Environment { Env.Remote: not null }, _) or (_, CompareSide.Environment { Env.Remote: not null }) =>
            "Needs the environments themselves, not an App Service or Function App (env@remote).",
        (CompareSide.Environment l, CompareSide.Environment r) when l.Env == r.Env => "Needs two different environments.",
        _ => null,
    };
}
