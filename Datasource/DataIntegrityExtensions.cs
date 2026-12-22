using CargoHUB.Logics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CargoHUB.Datasource;

public static class DataIntegrityExtensions
{
    // Safe entry point matching DatabaseMigrationExtensions and PersonalDataEncryptionExtensions.
    // Defaults to DryRun = true so no records are ever altered unless explicitly requested.
    public static async Task<DataIntegrityReport> RunDataIntegrityCheckAsync(
        this IServiceProvider services,
        DataIntegrityRepairOptions? options = null)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();
        var logger = scope.ServiceProvider.GetService<ILogger<DataIntegrityLogic>>();

        var logic = scope.ServiceProvider.GetService<DataIntegrityLogic>()
            ?? new DataIntegrityLogic(dbContext, logger);
        return logic.InspectAndRepair(options ?? new DataIntegrityRepairOptions { DryRun = true });
    }
}
