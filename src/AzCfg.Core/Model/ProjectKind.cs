namespace AzCfg.Core.Model;

/// <summary>What a project is, for target conventions (ADR 0017 D7). Set by the project detector from the <c>.csproj</c>.</summary>
public enum ProjectKind
{
    /// <summary>Class library or test project: no local targets of its own.</summary>
    Library,

    /// <summary><c>Microsoft.NET.Sdk.Web</c>.</summary>
    Web,

    /// <summary>Any other application (worker SDK, console host).</summary>
    Worker,

    /// <summary>Azure Functions, isolated or in-process (<c>AzureFunctionsVersion</c> or a Functions SDK package).</summary>
    Functions,
}
