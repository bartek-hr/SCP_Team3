using CargoHUB.Access;
using CargoHUB.Models;

namespace CargoHUB.Security;

// Checks the API key and the rights of the app the same way the legacy Python API does:
// the key comes from the API_KEY header, an unknown or missing key gives 401, and a key
// without the right for this resource and method gives 403. Both have an empty body.
public static class ApiKeyAuthorization
{
    public const string HeaderName = "API_KEY";

    // Routes the legacy API does not have. They follow the rights of the resource they belong to.
    private static readonly Dictionary<string, string> ParentResources = new(StringComparer.OrdinalIgnoreCase)
    {
        ["orderitems"] = "orders",
        ["shipmentitems"] = "shipments",
        ["transferitems"] = "transfers",
    };

    public static IApplicationBuilder UseApiKeyAuthorization(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (!IsApiRequest(context.Request.Path))
            {
                await next(context);
                return;
            }

            string? key = context.Request.Headers[HeaderName];
            ApiKey? apiKey = string.IsNullOrEmpty(key)
                ? null
                : context.RequestServices.GetRequiredService<ApiKeyAccess>().GetByHash(ApiKeyHasher.Hash(key));
            if (apiKey is null)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            if (!HasAccess(apiKey, context.Request.Path, context.Request.Method))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next(context);
        });

    // Documentation, Swagger and the health check stay open; only /api/v1, /api/v2, ... are guarded.
    public static bool IsApiRequest(PathString path) =>
        path.Value?.StartsWith("/api/v", StringComparison.OrdinalIgnoreCase) is true;

    public static bool HasAccess(ApiKey apiKey, PathString path, string method)
    {
        // "/api/v1/warehouses/3" -> the resource is always the third segment.
        string[] segments = (path.Value ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 3)
        {
            return false;
        }

        string resource = ParentResources.GetValueOrDefault(segments[2], segments[2]);
        return apiKey.Permissions.Any(permission =>
            string.Equals(permission.Resource, resource, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(permission.Method, method, StringComparison.OrdinalIgnoreCase));
    }
}
