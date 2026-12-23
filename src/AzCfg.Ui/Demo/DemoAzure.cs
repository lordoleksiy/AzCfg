using AzCfg.Core.Mapping;
using AzCfg.Core.Model;
using AzCfg.Infrastructure.InMemory;

namespace AzCfg.Ui.Demo;

/// <summary>
/// The in-memory Azure of the demo: stores <c>appcs-shop-&lt;env&gt;</c> and vaults <c>kv-shop-&lt;env&gt;</c> for <c>dev</c>, <c>stage</c>
/// and <c>prod</c>; per environment 34 plain keys and 6 secrets of service <c>orders</c>, 10 <c>global:</c> keys and 8 keys of service
/// <c>billing</c>, plus 5 keys and 1 secret of service <c>storefront</c>; <see cref="DemoMapWorld"/> adds services without a project and unreferenced secrets for the environment map. <c>stage</c> carries a duplicate-label key; <c>dev</c> has one key the others lack and <c>prod</c> one dead Key Vault reference (problems panel); <c>prod</c> differs from <c>stage</c> in exactly 5 plain keys.
/// Secret values are fake and exist only in the in-memory vault.
/// Apps (ADR 0014 amendment 3 rule 7): <c>orders-func-dev</c> (Function App of <c>Orders.Functions</c>), <c>storefront-web-dev</c>
/// (web app of <c>Storefront.Web</c>) and the unbound <c>notify-func-dev</c>, with App Settings that fill every migration group for
/// <c>dev</c> (see <see cref="PopulateApps"/>).
/// </summary>
public static class DemoAzure
{
    public const string Service = "orders";

    /// <summary>The service of <c>Storefront.Web</c>, the web project bound with its values in <c>appsettings.json</c> (ADR 0017).</summary>
    public const string StorefrontService = "storefront";

    private static readonly (string Key, string Value)[] OrdersKeys =
    [
        ("Orders:PageSize", "25"), ("Orders:MaxItemsPerOrder", "100"), ("Orders:DefaultCurrency", "EUR"), ("Orders:ReservationMinutes", "15"),
        ("Orders:AllowBackorders", "false"), ("Cache:Provider", "Redis"), ("Cache:Ttl", "300"), ("Cache:Prefix", "orders"), ("Cache:Enabled", "true"),
        ("Features:Payments:Enabled", "true"), ("Features:Wishlist:Enabled", "false"), ("Features:NewCheckout:Enabled", "false"),
        ("Features:Recommendations:Enabled", "true"), ("Payments:Provider", "Stripe"), ("Payments:Timeout", "30"), ("Payments:Retries", "3"),
        ("Payments:Webhook:Path", "/hooks/payments"), ("Messaging:Provider", "ServiceBus"), ("Messaging:Queues:Orders", "orders-created"),
        ("Messaging:Queues:Shipping", "shipping-requests"), ("Messaging:Retry:Max", "5"), ("Auth:Authority", "https://login.shop.example"),
        ("Auth:Audience", "orders-api"), ("Auth:Jwt:Issuer", "https://orders.shop.example"), ("Auth:Jwt:ExpiryMinutes", "60"),
        ("Smtp:Host", "smtp.shop.example"), ("Smtp:Port", "587"), ("Smtp:From", "orders@shop.example"), ("Smtp:UseTls", "true"),
        ("Http:Client:Timeout", "20"), ("Http:Client:Retries", "2"), ("Http:Cors:Origins", "https://shop.example"), ("Telemetry:SamplingRatio", "0.1"),
        ("Timeout", "30"),
    ];

    private static readonly string[] SecretKeys =
    [
        "ConnectionStrings:Orders", "Messaging:ServiceBus:ConnectionString", "Payments:Stripe:ApiKey", "Auth:Jwt:SigningKey", "Smtp:Password", "Redis:Password",
    ];

    private static readonly (string Key, string Value)[] GlobalKeys =
    [
        ("Logging:LogLevel:Default", "Information"), ("Logging:LogLevel:Microsoft.AspNetCore", "Warning"), ("Serilog:MinimumLevel", "Information"),
        ("Company:Name", "Shop"), ("Company:SupportEmail", "support@shop.example"), ("Localization:DefaultCulture", "en-US"), ("Health:Path", "/healthz"),
        ("Tracing:Enabled", "true"), ("Tracing:Endpoint", "https://otel.shop.example"), ("Platform:Region", "westeurope"),
    ];

    private static readonly (string Key, string Value)[] BillingKeys =
    [
        ("Invoices:Currency", "EUR"), ("Invoices:DueDays", "14"), ("Invoices:Prefix", "INV"), ("Worker:Interval", "60"), ("Worker:BatchSize", "100"),
        ("Worker:Enabled", "true"), ("Tax:Provider", "Internal"), ("Tax:DefaultRate", "0.21"),
    ];

    private static readonly (string Key, string Value)[] StorefrontKeys =
    [
        ("Storefront:Title", "Shop"), ("Storefront:PageSize", "24"), ("Storefront:Theme", "light"), ("Cdn:BaseUrl", "https://cdn.shop.example"),
        ("Search:Provider", "Elastic"),
    ];

    private static readonly Dictionary<string, Dictionary<string, string>> Overrides = new()
    {
        ["dev"] = new()
        {
            ["Orders:PageSize"] = "10",
            ["Cache:Provider"] = "Memory",
            ["Features:NewCheckout:Enabled"] = "true",
            ["Features:Wishlist:Enabled"] = "true",
            ["Payments:Provider"] = "Fake",
            ["Telemetry:SamplingRatio"] = "1.0",
            ["Smtp:Host"] = "localhost",
            ["Smtp:Port"] = "1025",
            ["Http:Cors:Origins"] = "http://localhost:5173",
        },
        ["stage"] = [],
        ["prod"] = new()
        {
            ["Orders:PageSize"] = "50",
            ["Cache:Ttl"] = "900",
            ["Telemetry:SamplingRatio"] = "0.05",
            ["Payments:Retries"] = "5",
            ["Messaging:Retry:Max"] = "10",
        },
    };

    public static IReadOnlyList<ConfigEnvironment> Environments { get; } =
    [
        new("dev", StoreUri("dev"), null, false),
        new("stage", StoreUri("stage"), null, false),
        new("prod", StoreUri("prod"), null, true),
    ];

    public static Uri StoreUri(string environment) => new($"https://appcs-shop-{environment}.azconfig.io");

    public static Uri VaultUri(string environment) => new($"https://kv-shop-{environment}.vault.azure.net");

    public const string OrdersFunctionsApp = "orders-func-dev";

    public const string StorefrontWebApp = "storefront-web-dev";

    public const string NotifyFunctionsApp = "notify-func-dev";

    /// <summary>Remote name of <see cref="OrdersFunctionsApp"/> in the binding of <c>Orders.Functions</c>.</summary>
    public const string FunctionsRemote = "func";

    /// <summary>Remote name of <see cref="StorefrontWebApp"/> in the binding of <c>Storefront.Web</c>.</summary>
    public const string WebRemote = "web";

    /// <summary>Adds the three stores and vaults with their keys and secrets and the three apps to <paramref name="world"/>; returns the apps' resource ids.</summary>
    public static DemoApps Populate(InMemoryWorld world)
    {
        foreach (var env in Environments.Select(e => e.Name))
        {
            var (store, vault) = (StoreUri(env).ToString(), VaultUri(env).ToString());
            world.Discovery.AddStore($"appcs-shop-{env}", store, new Dictionary<string, string> { ["environment"] = env });
            world.Discovery.AddVault($"kv-shop-{env}", vault);
            foreach (var (key, value) in OrdersKeys)
            {
                world.AppConfig.Set(store, $"orders:{key}", Overrides[env].GetValueOrDefault(key, value));
            }

            foreach (var key in SecretKeys)
            {
                var name = KeyMapper.ToKeyVaultSecretName($"orders:{key}");
                world.AppConfig.SetSecretReference(store, $"orders:{key}", world.Secrets.Add(vault, name, $"demo-{env}-{name}"));
            }

            foreach (var (key, value) in GlobalKeys)
            {
                world.AppConfig.Set(store, $"global:{key}", env == "dev" && key == "Logging:LogLevel:Default" ? "Debug" : value);
            }

            foreach (var (key, value) in BillingKeys)
            {
                world.AppConfig.Set(store, $"billing:{key}", value);
            }

            foreach (var (key, value) in StorefrontKeys)
            {
                world.AppConfig.Set(store, $"{StorefrontService}:{key}", value);
            }

            var searchKey = KeyMapper.ToKeyVaultSecretName($"{StorefrontService}:Search:ApiKey");
            world.AppConfig.SetSecretReference(store, $"{StorefrontService}:Search:ApiKey", world.Secrets.Add(vault, searchKey, $"demo-{env}-{searchKey}"));
            DemoMapWorld.Populate(world, env);
        }

        world.AppConfig.Set(StoreUri("stage").ToString(), "orders:Timeout", "45", "Staging");

        // Problems panel (UX1): a key only dev has (missing in stage and prod) and a prod reference to a secret that was never created.
        world.AppConfig.Set(StoreUri("dev").ToString(), "orders:Features:Experiments:Enabled", "true");
        // ADR 0024: a secret only dev has, so Compare > Prepare transfer shows a row that needs a value (dev -> stage).
        var experimentsKey = KeyMapper.ToKeyVaultSecretName("orders:Features:Experiments:ApiKey");
        world.AppConfig.SetSecretReference(StoreUri("dev").ToString(), "orders:Features:Experiments:ApiKey", world.Secrets.Add(VaultUri("dev").ToString(), experimentsKey, $"demo-dev-{experimentsKey}"));
        world.AppConfig.SetSecretReference(StoreUri("prod").ToString(), "orders:Reports:StorageKey", new Uri($"{VaultUri("prod").GetLeftPart(UriPartial.Authority)}/secrets/orders--Reports--StorageKey"));
        return PopulateApps(world);
    }

    /// <summary>
    /// Two apps with App Settings against the <c>dev</c> store, one unbound app. <c>orders-func-dev</c> (service <c>orders</c>) holds
    /// platform keys and a <c>ServiceBus:*</c> connection (Keep), one setting App Configuration has with the same value (already
    /// there) and one with another (drift), three it lacks (one a Key Vault reference to an existing secret) and one value both apps
    /// share (global candidate). <c>storefront-web-dev</c> (service <c>storefront</c>) adds the shared one and a setting of its own.
    /// </summary>
    private static DemoApps PopulateApps(InMemoryWorld world)
    {
        var vault = VaultUri("dev").ToString();
        var ordersId = world.Discovery.AddApp(OrdersFunctionsApp, $"{OrdersFunctionsApp}.azurewebsites.net");
        var storefrontId = world.Discovery.AddApp(StorefrontWebApp, $"{StorefrontWebApp}.azurewebsites.net");
        var notifyId = world.Discovery.AddApp(NotifyFunctionsApp, $"{NotifyFunctionsApp}.azurewebsites.net");
        var webhook = world.Secrets.Add(vault, KeyMapper.ToKeyVaultSecretName("orders:Payments:WebhookSecret"), "demo-dev-webhook-secret");
        world.AppSettings.Seed(ordersId, new Dictionary<string, string>
        {
            ["WEBSITE_RUN_FROM_PACKAGE"] = "1",
            ["FUNCTIONS_WORKER_RUNTIME"] = "dotnet-isolated",
            ["AzureWebJobsStorage"] = "UseDevelopmentStorage=true",
            ["ServiceBus__Connection"] = "Endpoint=sb://shop-dev.servicebus.windows.net/;Authentication=Managed Identity",
            ["Orders__PageSize"] = "10",
            ["Cache__Ttl"] = "120",
            ["Orders__BatchSize"] = "20",
            ["Orders__RetryDelaySeconds"] = "5",
            ["Payments__WebhookSecret"] = $"@Microsoft.KeyVault(SecretUri={webhook.AbsoluteUri})",
            ["Observability__Sink"] = "https://logs.shop.example",
        });
        world.AppSettings.Seed(storefrontId, new Dictionary<string, string>
        {
            ["WEBSITE_NODE_DEFAULT_VERSION"] = "~20",
            ["Observability__Sink"] = "https://logs.shop.example",
            ["Storefront__Banner"] = "Spring sale",
        });
        world.AppSettings.Seed(notifyId, new Dictionary<string, string>
        {
            ["FUNCTIONS_WORKER_RUNTIME"] = "dotnet-isolated",
            ["Notify__Sender"] = "noreply@shop.example",
        });
        return new DemoApps(ordersId, storefrontId, notifyId);
    }
}
