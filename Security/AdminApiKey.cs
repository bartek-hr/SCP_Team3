using CargoHUB.Datasource;
using CargoHUB.Models;
using Microsoft.EntityFrameworkCore;

namespace CargoHUB.Security;

// Synced into ApiKeys so ApiKeyAuthorization handles the admin key like any other app.
public static class AdminApiKey
{
    public const string EnvironmentVariable = "CARGOHUB_ADMIN_API_KEY";
    public const string App = "user_admin_portal";

    // An unsalted SHA-256 hash is only safe for a long random key.
    public const int MinimumLength = 32;

    private static readonly string[] Resources = ["users", "roles"];

    // Removes the app when unset so a previously configured key stops working.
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

        key = key.Trim();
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

        // Diff instead of replacing to avoid hitting the unique index on (api_key_id, resource, method).
        (string Resource, string Method)[] rights = Resources
            .SelectMany(resource => ApiResources.Methods.Select(method => (resource, method)))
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
