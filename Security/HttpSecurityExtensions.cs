using Microsoft.AspNetCore.HttpOverrides;

namespace CargoHUB.Security;

// Browser-facing HTTP hardening: forwarded headers from the local proxy, an explicit
// CORS allow-list and a fixed set of security response headers.
public static class HttpSecurityExtensions
{
    public const string AllowedOriginsKey = "Cors:AllowedOrigins";

    private static readonly string[] s_allowedMethods = ["GET", "POST", "PUT", "PATCH", "DELETE"];
    private static readonly string[] s_allowedHeaders = [ApiKeyAuthorization.HeaderName, "Content-Type"];
    private static readonly TimeSpan s_preflightMaxAge = TimeSpan.FromMinutes(10);

    // Reads and validates the configured CORS origins. An invalid entry stops the
    // application in every environment, so a typo never silently widens or breaks access.
    public static string[] ResolveAllowedOrigins(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        IConfigurationSection section = configuration.GetSection(AllowedOriginsKey);
        if (section.Value is not null)
        {
            throw new InvalidOperationException(
                $"{AllowedOriginsKey} must be a list of origins (for example Cors__AllowedOrigins__0), not a single value.");
        }

        string[] configuredOrigins = section.Get<string[]>() ?? [];
        List<string> origins = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (string? configured in configuredOrigins)
        {
            if (string.IsNullOrWhiteSpace(configured))
            {
                throw new InvalidOperationException($"{AllowedOriginsKey} contains an empty entry.");
            }

            string trimmed = configured.Trim();
            if (trimmed.Contains('*'))
            {
                throw new InvalidOperationException(
                    $"{AllowedOriginsKey} entry '{trimmed}' is not allowed: wildcards are not supported, list every origin explicitly.");
            }

            string withoutTrailingSlash = trimmed.EndsWith('/') ? trimmed[..^1] : trimmed;
            if (trimmed.Contains('?') ||
                trimmed.Contains('#') ||
                !Uri.TryCreate(withoutTrailingSlash, UriKind.Absolute, out Uri? uri) ||
                !(uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                  uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) ||
                string.IsNullOrEmpty(uri.Host) ||
                !string.IsNullOrEmpty(uri.UserInfo) ||
                !string.IsNullOrEmpty(uri.Query) ||
                !string.IsNullOrEmpty(uri.Fragment) ||
                uri.AbsolutePath != "/")
            {
                throw new InvalidOperationException(
                    $"{AllowedOriginsKey} entry '{trimmed}' is not a valid origin. Use scheme and host (and port) only, for example 'https://app.example.com'.");
            }

            string origin = uri.GetLeftPart(UriPartial.Authority);
            if (seen.Add(origin))
            {
                origins.Add(origin);
            }
        }

        return [.. origins];
    }

    public static IServiceCollection AddHttpSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // Production traffic can reach the app only through the local nginx proxy, which
        // sets the original scheme and client IP. App containers have no published ports.
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        string[] allowedOrigins = ResolveAllowedOrigins(configuration);

        // Without configured origins the policy allows none, so browsers on other origins are refused.
        services.AddCors(options =>
            options.AddDefaultPolicy(policy =>
            {
                if (allowedOrigins.Length > 0)
                {
                    policy.WithOrigins(allowedOrigins)
                        .WithMethods(s_allowedMethods)
                        .WithHeaders(s_allowedHeaders)
                        .SetPreflightMaxAge(s_preflightMaxAge);
                }
            }));

        return services;
    }

    public static WebApplication UseHttpSecurity(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        bool isDevelopment = app.Environment.IsDevelopment();

        app.UseForwardedHeaders();

        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                IHeaderDictionary headers = context.Response.Headers;
                headers.TryAdd("X-Content-Type-Options", "nosniff");
                headers.TryAdd("X-Frame-Options", "DENY");
                headers.TryAdd("Referrer-Policy", "no-referrer");
                headers.TryAdd("Permissions-Policy", "camera=(), microphone=(), geolocation=()");
                headers.TryAdd(
                    "Content-Security-Policy",
                    ApiKeyAuthorization.IsApiRequest(context.Request.Path)
                        ? "default-src 'none'; frame-ancestors 'none'"
                        : "frame-ancestors 'none'");

                if (!isDevelopment && context.Request.IsHttps)
                {
                    headers.TryAdd("Strict-Transport-Security", "max-age=31536000");
                }

                return Task.CompletedTask;
            });

            await next(context);
        });

        app.UseCors();

        return app;
    }
}
