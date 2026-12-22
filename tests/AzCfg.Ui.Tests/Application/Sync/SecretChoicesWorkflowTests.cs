using System.Reflection;
using AzCfg.Core.Model;
using AzCfg.Core.Sync;
using AzCfg.Core.UseCases;
using AzCfg.Ui.Application.Sync;

namespace AzCfg.Ui.Tests.Application.Sync;

/// <summary>The review's per-secret choices reach <c>PushSource.LocalFiles.SecretChoices</c> (ADR 0018 amendment 2, B3).</summary>
public sealed class SecretChoicesWorkflowTests
{
    private static readonly ConfigEnvironment Env = new("dev", new Uri("https://dev.azconfig.io"), null, false);

    private static ProjectBinding Binding()
    {
        var target = new LocalTargetBinding(LocalTargetKind.UserSecrets, "C:/src/Crm/Crm.csproj", LocalFileFormat.NestedJson);
        return new ProjectBinding("C:/src/Crm", "crm", target, target, new Dictionary<string, Uri>(), "dev");
    }

    private static (SyncWorkflowService Workflow, SourceSpy Spy) Create()
    {
        var spy = DispatchProxy.Create<ISyncService, SourceSpy>();
        return (new SyncWorkflowService(spy, null!, null!), (SourceSpy)(object)spy);
    }

    [Fact]
    public async Task PreviewPushAsync_PassesTheChoicesAsSecretChoices()
    {
        var (workflow, spy) = Create();
        SecretChoice[] choices = [new("Api:Key", ConfigScope.Service, "shared--key"), new("Db:Pw", ConfigScope.Global, null)];

        await workflow.PreviewPushAsync(Binding(), Env, false, [], [], [], choices, CancellationToken.None);

        var source = Assert.IsType<PushSource.LocalFiles>(spy.Source);
        Assert.Equal(choices, source.SecretChoices);
    }

    [Fact]
    public async Task PreviewPushAsync_WithoutChoices_LeavesSecretChoicesNull()
    {
        var (workflow, spy) = Create();

        await workflow.PreviewPushAsync(Binding(), Env, false, [], [], [], CancellationToken.None);

        Assert.Null(Assert.IsType<PushSource.LocalFiles>(spy.Source).SecretChoices);
    }

    /// <summary>An <see cref="ISyncService"/> that records the source of <c>PlanPushAsync</c> and returns an empty plan.</summary>
    public class SourceSpy : DispatchProxy
    {
        public PushSource? Source { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != nameof(ISyncService.PlanPushAsync))
            {
                throw new NotSupportedException(targetMethod?.Name);
            }

            Source = (PushSource)args![2]!;
            return Task.FromResult(new SyncPlan((ProjectBinding)args[0]!, (ConfigEnvironment)args[1]!, [], [], false, false));
        }
    }
}
