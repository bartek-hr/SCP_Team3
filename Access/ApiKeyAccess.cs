using CargoHUB.Datasource;
using CargoHUB.Models;
using Microsoft.EntityFrameworkCore;

namespace CargoHUB.Access;

public sealed class ApiKeyAccess(CargoHubDbContext context)
{
    public ApiKey? GetByHash(string keyHash) =>
        context.ApiKeys
            .AsNoTracking()
            .Include(apiKey => apiKey.Permissions)
            .SingleOrDefault(apiKey => apiKey.KeyHash == keyHash);
}
