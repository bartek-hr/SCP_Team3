using CargoHUB.Datasource;
using CargoHUB.Models;
using Microsoft.EntityFrameworkCore;

namespace CargoHUB.Security;

// The key of the app that manages users and roles through /api/v2/users and /api/v2/roles.
// Unlike the legacy keys it is never in the repository: it comes from the environment and
// only its hash is stored, as an app in ApiKeys, so ApiKeyAuthorization handles it like any other key.
public static class AdminApiKey
{
    public const string EnvironmentVariable = "CARGOHUB_ADMIN_API_KEY";
    public const string App = "user_admin_portal";

    // An unsalted SHA-256 hash is only safe for a long random key.
    public const int MinimumLength = 32;

    private static readonly string[] Resources = ["users", "roles"];
    private static readonly string[] Methods = ["get", "post", "put", "delete"];

    // Runs at startup, after the migrations. Without a key the app is removed, so a key that was
    // set once stops working as soon as it is taken out of the environment. A new key replaces the old one.
    public static async Task SyncAdminApiKeyAsync(this IServiceProvider services, string? key)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();

        ApiKey? apiKey = await dbContext.ApiKeys
            .Include(stored => stored.Permissions)
            .SingleOrDefaultAsync(stored => stored.App == App);

        if (string.IsNullOrWhiteSpace(key))
        {
            if (apiKey is not null)
            {
                dbContext.ApiKeys.Remove(apiKey);
                await dbContext.SaveChangesAsync();
            }

            return;
        }

        if (key.Length < MinimumLength)
        {
            throw new InvalidOperationException(
                $"Environment variable {EnvironmentVariable} must be at least {MinimumLength} characters long, " +
                "for example the output of 'openssl rand -base64 32'.");
        }

        string keyHash = ApiKeyHasher.Hash(key);
        if (await dbContext.ApiKeys.AnyAsync(stored => stored.KeyHash == keyHash && stored.App != App))
        {
            throw new InvalidOperationException($"Environment variable {EnvironmentVariable} holds the key of another app.");
        }

        if (apiKey is null)
        {
            apiKey = new ApiKey { App = App };
            dbContext.ApiKeys.Add(apiKey);
        }

        apiKey.KeyHash = keyHash;

        // Only add and remove the differences, so an unchanged right is never deleted and inserted again.
        (string Resource, string Method)[] rights = Resources
            .SelectMany(resource => Methods.Select(method => (resource, method)))
            .ToArray();
        apiKey.Permissions.RemoveAll(permission => !rights.Contains((permission.Resource, permission.Method)));
        foreach ((string resource, string method) in rights)
        {
            if (!apiKey.Permissions.Any(permission => permission.Resource == resource && permission.Method == method))
            {
                apiKey.Permissions.Add(new ApiKeyPermission { Resource = resource, Method = method });
            }
        }

        await dbContext.SaveChangesAsync();
    }
}
