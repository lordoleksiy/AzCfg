using Microsoft.JSInterop;

namespace AzCfg.Ui.Tests.Components.KeyTree;

/// <summary>A JS runtime whose <c>import</c> stays pending until <see cref="Loaded"/> is completed; it is also the module that import returns.</summary>
internal sealed class PendingModuleJsRuntime : IJSRuntime, IJSObjectReference
{
    public TaskCompletionSource Loaded { get; } = new();

    public bool ImportStarted { get; private set; }

    public List<string> ModuleCalls { get; } = [];

    public bool ModuleDisposed { get; private set; }

    async ValueTask<TValue> IJSRuntime.InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        if (identifier != "import")
        {
            return default!;
        }

        ImportStarted = true;
        await Loaded.Task;
        return (TValue)(object)this;
    }

    ValueTask<TValue> IJSRuntime.InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
        ((IJSRuntime)this).InvokeAsync<TValue>(identifier, args);

    ValueTask<TValue> IJSObjectReference.InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        ModuleCalls.Add(identifier);
        return ValueTask.FromResult<TValue>(default!);
    }

    ValueTask<TValue> IJSObjectReference.InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
        ((IJSObjectReference)this).InvokeAsync<TValue>(identifier, args);

    public ValueTask DisposeAsync()
    {
        ModuleDisposed = true;
        return ValueTask.CompletedTask;
    }
}
