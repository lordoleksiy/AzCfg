using System.Security.Claims;
using System.Text.RegularExpressions;
using AzCfg.Ui.Application.Launch;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.StaticAssets;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AzCfg.Ui.Hosting;

/// <summary>
/// Loopback token login, cookie auth, fallback policy and security headers (AD-1, G21, G22). The composition root calls
/// <see cref="AddAzCfgHostSecurity"/>, <see cref="UseAzCfgHostSecurity"/> and <see cref="MapAzCfgEndpoints"/>.
/// 1.4.1: the announced login URL carries the launch request of <c>azcfg ui [PATH]</c> (<c>&amp;launch=&lt;id&gt;</c>, forwarded by
/// <c>/login</c> to <c>/?launch=&lt;id&gt;</c>); a real host records itself for a second launch (<see cref="RunningHost"/>), which
/// reaches it through <c>POST /api/launch</c> with the login token.
/// </summary>
public static partial class HostSecurityExtensions
{
    public const string CookieName = "azcfg_ui";

    /// <summary>Token, cookie authentication (<c>azcfg_ui</c>, 401 instead of redirects), the authenticated-user fallback policy and the browser launcher.</summary>
    public static IServiceCollection AddAzCfgHostSecurity(this IServiceCollection services)
    {
        services.TryAddSingleton<AccessToken>();
        services.TryAddSingleton<BrowserLauncher>();
        services.TryAddSingleton<LaunchRequests>();
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = CookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.Cookie.Path = "/";
                options.Events.OnRedirectToLogin = Unauthorized;
                options.Events.OnRedirectToAccessDenied = Unauthorized;
            });
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder()
                .RequireAssertion(context => context.User.Identity?.IsAuthenticated == true || IsStaticAsset(context.Resource))
                .Build());
        return services;
    }

    public static WebApplication UseAzCfgHostSecurity(this WebApplication app)
    {
        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseAuthentication();
        app.UseAuthorization();
        app.Lifetime.ApplicationStarted.Register(() => Announce(app));
        return app;
    }

    public static WebApplication MapAzCfgEndpoints(this WebApplication app)
    {
        app.MapGet("/login", LoginAsync).AllowAnonymous();
        app.MapPost("/api/launch", Launch).AllowAnonymous();
        return app;
    }

    private static async Task<IResult> LoginAsync(HttpContext context, AccessToken token, string? t, string? launch)
    {
        if (!token.Matches(t))
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "azcfg")], CookieAuthenticationDefaults.AuthenticationScheme);
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        return Results.Redirect(launch is not null && LaunchId().IsMatch(launch) ? $"/?launch={launch}" : "/");
    }

    /// <summary>A second <c>azcfg ui</c> (<see cref="RunningHost"/>): queues its launch request and returns the login URL that opens it.</summary>
    private static IResult Launch(HttpContext context, AccessToken token, LaunchRequests launches, UiHostOptions options, RunningHost.LaunchBody body)
    {
        if (!token.Matches(context.Request.Headers[RunningHost.TokenHeader].ToString()) || options.Demo is not null || (body.Path is null && body.Review is null))
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        if (body.Review is not null && LaunchTargets.ReviewPath(body.Review) is null)
        {
            return Results.StatusCode(StatusCodes.Status400BadRequest); // a plan file is given as a full local path only
        }

        var id = launches.Add(LaunchTargets.Resolve(body.Path, body.IsDefault, body.Review));
        return Results.Json(new RunningHost.LaunchReply($"{context.Request.Scheme}://{context.Request.Host}/login?t={token.Value}&launch={id}"));
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex LaunchId();

    private static Task Unauthorized(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    private static bool IsStaticAsset(object? resource) =>
        resource is HttpContext context && context.GetEndpoint()?.Metadata.GetMetadata<StaticAssetDescriptor>() is not null;

    /// <summary>
    /// What the first launch of the host opens: the folder of <c>azcfg ui [PATH]</c> (not in the demo, which opens its own workspace) and the
    /// plan file of <c>--review</c> (also in the demo); <c>null</c> when it opens nothing.
    /// </summary>
    public static LaunchRequest? InitialLaunch(UiHostOptions options)
    {
        var review = LaunchTargets.ReviewPath(options.Review);
        return options.Demo is null && options.Open is not null
            ? LaunchTargets.Resolve(options.Open, options.OpenIsDefault, review)
            : review is null ? null : new LaunchRequest(null, Review: review);
    }

    /// <summary>Prints the real login URL (G22) to the console only — never through <see cref="ILogger"/> — and opens the browser unless <c>--no-browser</c>.</summary>
    private static void Announce(WebApplication app)
    {
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault();
        if (address is null)
        {
            return;
        }

        var options = app.Services.GetRequiredService<UiHostOptions>();
        var token = app.Services.GetRequiredService<AccessToken>().Value;
        var launch = InitialLaunch(options) is { } request ? $"&launch={app.Services.GetRequiredService<LaunchRequests>().Add(request)}" : string.Empty;
        var url = $"{address.TrimEnd('/')}/login?t={token}{launch}";
        if (options.Demo is null)
        {
            RunningHost.Write(options.StateRoot, new RunningHostInfo(Environment.ProcessId, address.TrimEnd('/'), token));
            app.Lifetime.ApplicationStopping.Register(() => RunningHost.Delete(options.StateRoot, Environment.ProcessId));
        }

        Console.WriteLine(options.Json ? System.Text.Json.JsonSerializer.Serialize(new { url }) : url);
        if (!options.NoBrowser)
        {
            app.Services.GetRequiredService<BrowserLauncher>().TryOpen(url);
        }
    }
}
