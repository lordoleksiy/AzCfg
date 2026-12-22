using AzCfg.Core.Mapping;
using AzCfg.Infrastructure.InMemory;

namespace AzCfg.Ui.Demo;

/// <summary>
/// The part of <see cref="DemoAzure"/> that feeds the environment map (ADR 0023): services nobody has bound a project for
/// (<c>billing</c>, <c>notifications</c>, <c>identity</c>) with every situation the map shows, and secrets that nothing references.
/// <list type="bullet">
/// <item><c>billing</c>: values that differ in <c>dev</c> only.</item>
/// <item><c>notifications</c>: a key only <c>dev</c> has, a global key (<c>Logging:LogLevel:Default</c>) overridden in <c>dev</c> and inherited elsewhere,
/// a reference with the same secret name in every vault and one whose name differs in <c>dev</c>.</item>
/// <item><c>identity</c>: <c>dev</c> lacks a key the others have, a plain value in <c>dev</c> against a reference elsewhere, and a reference with the same name everywhere.</item>
/// <item>Unreferenced secrets: 3 in <c>dev</c>, 2 in <c>stage</c>, 4 in <c>prod</c>, one of them disabled. All values are fake.</item>
/// </list>
/// The stage/prod difference of the main story (<see cref="DemoAzure"/>) stays at five plain keys: everything here differs only in <c>dev</c>.
/// </summary>
public static class DemoMapWorld
{
    public const string Notifications = "notifications";

    public const string Identity = "identity";

    /// <summary>Names of the unreferenced secrets per environment (ADR 0023 D6); the one listed in <see cref="DisabledSecret"/> is disabled.</summary>
    public static IReadOnlyDictionary<string, string[]> UnreferencedSecrets { get; } = new Dictionary<string, string[]>
    {
        ["dev"] = ["legacy--Smtp--Password", "billing--Tax--OldApiKey", "scratch--Experiment--Token"],
        ["stage"] = ["legacy--Smtp--Password", "notifications--Sms--PreviousToken"],
        ["prod"] = ["legacy--Smtp--Password", "identity--Signing--PreviousKey", "billing--Tax--OldApiKey", "notifications--Sms--PreviousToken"],
    };

    /// <summary>The disabled unreferenced secret: environment and name.</summary>
    public static (string Environment, string Name) DisabledSecret { get; } = ("prod", "identity--Signing--PreviousKey");

    public static void Populate(InMemoryWorld world, string env)
    {
        var (store, vault) = (DemoAzure.StoreUri(env).ToString(), DemoAzure.VaultUri(env).ToString());
        var dev = env == "dev";
        void Plain(string service, string key, string value) => world.AppConfig.Set(store, $"{service}:{key}", value);
        void Secret(string service, string key, string secretName) =>
            world.AppConfig.SetSecretReference(store, $"{service}:{key}", world.Secrets.Add(vault, secretName, $"demo-{env}-{secretName}"));

        // billing (the eight keys of DemoAzure): other values in dev
        Plain("billing", "Worker:Interval", dev ? "10" : "60");
        Plain("billing", "Tax:Provider", dev ? "Fake" : "Internal");

        Plain(Notifications, "Email:Sender", "noreply@shop.example");
        Plain(Notifications, "Email:Provider", dev ? "Smtp" : "SendGrid");
        Plain(Notifications, "Sms:Enabled", dev ? "false" : "true");
        Plain(Notifications, "Templates:Path", "templates/v2");
        if (dev)
        {
            Plain(Notifications, "Debug:CaptureOutbox", "true");
            Plain(Notifications, "Logging:LogLevel:Default", "Trace"); // overrides global:Logging:LogLevel:Default (Debug in dev)
        }

        Secret(Notifications, "Sms:AuthToken", "notifications--Sms--AuthToken");
        Secret(Notifications, "Email:ApiKey", dev ? "notifications--Email--SmtpPassword" : "notifications--Email--SendGridKey");

        Plain(Identity, "Authority:Issuer", dev ? "https://localhost:5001" : "https://login.shop.example");
        Plain(Identity, "Tokens:LifetimeMinutes", "60");
        Plain(Identity, "Mfa:Required", dev ? "false" : "true");
        if (!dev)
        {
            Plain(Identity, "Providers:Google:Enabled", "true"); // dev lacks it
            Secret(Identity, "Admin:Password", "identity--Admin--Password");
        }
        else
        {
            Plain(Identity, "Admin:Password", "demo-dev-only-password"); // plain in dev, a reference elsewhere
        }

        Secret(Identity, "Signing:Key", "identity--Signing--Key");

        foreach (var name in UnreferencedSecrets[env])
        {
            var uri = world.Secrets.Add(vault, name, $"demo-{env}-{name}");
            if ((env, name) == DisabledSecret)
            {
                world.Secrets.Disable(uri);
            }
        }
    }
}
