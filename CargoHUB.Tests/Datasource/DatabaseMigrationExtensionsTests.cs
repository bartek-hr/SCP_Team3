using CargoHUB.Datasource;
using CargoHUB.Models;
using CargoHUB.Tests.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Datasource;

[TestClass]
public sealed class DatabaseMigrationExtensionsTests
{
    [TestMethod]
    public async Task AppliesMigrationsUsingTheRegisteredCargoHubDbContextAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        using ServiceProvider services = new ServiceCollection()
            .AddDbContext<CargoHubDbContext>(options => options.UseSqlite(connection))
            .BuildServiceProvider();

        await services.ApplyMigrationsAsync();

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        CargoHubDbContext context = scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();

        Assert.AreEqual("Microsoft.EntityFrameworkCore.Sqlite", context.Database.ProviderName);
        Assert.IsTrue(await context.Database.CanConnectAsync());
        Assert.AreEqual(300, await context.Clients.CountAsync());
        Assert.AreEqual(3, await context.ItemTypes.CountAsync());
        Assert.AreEqual(
            "Single",
            await context.ItemTypes
                .Where(itemType => itemType.Id == 1)
                .Select(itemType => itemType.Name)
                .SingleAsync());
        Assert.AreEqual(
            "Jumbo Amersfoort Leusderweg",
            await context.Clients
                .Where(client => client.Id == 1)
                .Select(client => client.Name)
                .SingleAsync());
    }

    [TestMethod]
    public async Task SeedsWarehousesLocationsAndTransfersFromTheLegacyDataAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using ServiceProvider services = await MigrateAsync(connection);
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        CargoHubDbContext context = scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();

        Assert.AreEqual(6132, await context.Shipments.CountAsync());
        Assert.AreEqual(33660, await context.Set<ShipmentItem>().CountAsync());
        Shipment shipment = await context.Shipments.Include(row => row.Items).SingleAsync(row => row.Id == 1);
        Assert.AreEqual(1, shipment.OrderId);
        Assert.AreEqual(6, shipment.Items.Single(item => item.ItemId == 82).Amount);
        Assert.AreEqual(4854, await context.Orders.CountAsync());
        Assert.AreEqual(26498, await context.Set<OrderItem>().CountAsync());
        Order order = await context.Orders.Include(row => row.Items).SingleAsync(row => row.Id == 1);
        Assert.AreEqual(21.34m, order.Items.Single(item => item.ItemId == 82).UnitPrice);
        Assert.AreEqual(4800, await context.Inventories.CountAsync());
        Assert.AreEqual(458, (await context.Inventories.FindAsync(119, 124))!.QuantityOnHand);

        Assert.AreEqual(10, await context.Warehouses.CountAsync());
        Assert.AreEqual(400, await context.Locations.CountAsync());
        Assert.AreEqual(800, await context.Transfers.CountAsync());
        Assert.AreEqual(407, await context.Transfers.CountAsync(transfer => transfer.TransferStatus == TransferStatus.Processed));
        Assert.AreEqual(2370, await context.TransferItems.CountAsync());
        Assert.AreEqual(
            "Jumbo DC Veghel Ambient",
            await context.Warehouses.Where(warehouse => warehouse.Id == 1).Select(warehouse => warehouse.Name).SingleAsync());
        Assert.AreEqual(
            "VGH-AMB-B12-R6-B7",
            await context.Locations.Where(location => location.Id == 1).Select(location => location.Code).SingleAsync());

        Transfer transfer = await context.Transfers.Include(stored => stored.Items).SingleAsync(stored => stored.Id == 2);
        Assert.AreEqual(TransferStatus.Processed, transfer.TransferStatus);
        CollectionAssert.AreEqual(
            new[] { (154, 82), (365, 25), (272, 39) },
            transfer.Items!.OrderBy(item => item.Id).Select(item => (item.ItemId, item.Amount)).ToArray());
    }

    [TestMethod]
    public async Task MigratedSchemaRejectsRowsThatReferToMissingRecordsAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using ServiceProvider services = await MigrateAsync(connection);
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        CargoHubDbContext context = scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();

        context.Locations.Add(new Location { WarehouseId = 999, Code = "X", Name = "X" });
        await Assert.ThrowsExceptionAsync<DbUpdateException>(() => context.SaveChangesAsync());
        context.ChangeTracker.Clear();

        context.Transfers.Add(new Transfer { Reference = "X", FromLocationId = 1, ToLocationId = 999 });
        await Assert.ThrowsExceptionAsync<DbUpdateException>(() => context.SaveChangesAsync());
        context.ChangeTracker.Clear();

        context.Warehouses.Remove(await context.Warehouses.SingleAsync(warehouse => warehouse.Id == 1));
        await Assert.ThrowsExceptionAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [TestMethod]
    public async Task ImportsTheLegacyItemCatalogAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using ServiceProvider services = await MigrateAsync(connection);
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        CargoHubDbContext context = scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();

        Assert.AreEqual(14, await context.ItemLines.CountAsync());
        Assert.AreEqual(3, await context.ItemGroups.CountAsync());
        Assert.AreEqual(600, await context.Items.CountAsync());
        Item item = await context.Items.SingleAsync(row => row.Id == 1);
        Assert.AreEqual("ITM-000001", item.Code);
        Assert.AreEqual("4313291212776", item.Barcode);
        Assert.AreEqual(0.336m, item.UnitWeight);
        Assert.AreEqual(5, item.ItemLineId);
        Assert.AreEqual(17, item.SupplierId);

        // Every reference in the legacy data now points to a stored record.
        HashSet<int> itemIds = (await context.Items.Select(row => row.Id).ToListAsync()).ToHashSet();
        Assert.IsTrue((await context.Inventories.Select(row => row.ItemId).Distinct().ToListAsync()).All(itemIds.Contains));
        Assert.IsTrue((await context.OrderItems.Select(row => row.ItemId).Distinct().ToListAsync()).All(itemIds.Contains));
        Assert.IsTrue((await context.ShipmentItems.Select(row => row.ItemId).Distinct().ToListAsync()).All(itemIds.Contains));
        Assert.IsTrue((await context.TransferItems.Select(row => row.ItemId).Distinct().ToListAsync()).All(itemIds.Contains));
        Assert.IsFalse(await context.Items.AnyAsync(row =>
            !context.ItemTypes.Any(type => type.Id == row.ItemTypeId)
            || !context.Suppliers.Any(supplier => supplier.Id == row.SupplierId)));

        Item added = TestData.CreateCatalogItem(itemLineId: 5, itemGroupId: 3);
        context.Items.Add(added);
        await context.SaveChangesAsync();
        Assert.AreEqual(601, added.Id);
    }

    [TestMethod]
    public async Task MigratedSchemaHasIndexesOnLookupColumnsAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using ServiceProvider services = await MigrateAsync(connection);

        var indexes = new List<string>();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'index'";
        await using (SqliteDataReader reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                indexes.Add(reader.GetString(0));
            }
        }

        foreach (string index in new[]
                 {
                     "IX_Orders_client_id", "IX_Orders_ship_to_client_id", "IX_Orders_bill_to_client_id",
                     "IX_Orders_warehouse_id", "IX_OrderItems_item_id", "IX_Shipments_order_id",
                     "IX_ShipmentItems_item_id", "IX_TransferItems_item_id", "IX_Items_item_type_id",
                     "IX_Items_supplier_id", "IX_Inventories_LocationId",
                 })
        {
            CollectionAssert.Contains(indexes, index);
        }

        // The planner really uses the index for the lookup behind GET /clients/{id}/orders.
        command.CommandText = "EXPLAIN QUERY PLAN SELECT id FROM Orders WHERE client_id = 1";
        string plan = string.Empty;
        await using (SqliteDataReader reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                plan += reader.GetString(3);
            }
        }

        StringAssert.Contains(plan, "IX_Orders_client_id");
    }

    // The first six roles must give a person exactly the rights of the legacy app they used.
    [DataTestMethod]
    [DataRow("facility_manager", "facility_management")]
    [DataRow("receiving_clerk", "receiving_station")]
    [DataRow("shipping_clerk", "shipping_station")]
    [DataRow("order_picker", "order_picker")]
    [DataRow("warehouse_operator", "smartglass_reader")]
    [DataRow("analyst", "analytics_dashboard")]
    public async Task SeedsRolesWithTheRightsOfTheLegacyAppsAsync(string roleName, string app)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using ServiceProvider services = await MigrateAsync(connection);
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        CargoHubDbContext context = scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();

        Role role = await context.Roles.Include(stored => stored.Permissions).SingleAsync(stored => stored.Name == roleName);
        ApiKey apiKey = await context.ApiKeys.Include(stored => stored.Permissions).SingleAsync(stored => stored.App == app);

        CollectionAssert.AreEquivalent(
            apiKey.Permissions.Select(permission => $"{permission.Resource}:{permission.Method}").ToList(),
            role.Permissions.Select(permission => $"{permission.Resource}:{permission.Method}").ToList());
        Assert.IsFalse(string.IsNullOrWhiteSpace(role.Description));
    }

    [TestMethod]
    public async Task SeedsAUserAdminRoleThatOnlyManagesUsersAndRolesAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using ServiceProvider services = await MigrateAsync(connection);
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        CargoHubDbContext context = scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();

        Assert.AreEqual(7, await context.Roles.CountAsync());
        Assert.AreEqual(0, await context.Users.CountAsync());
        Role role = await context.Roles.Include(stored => stored.Permissions).SingleAsync(stored => stored.Name == "user_admin");
        CollectionAssert.AreEquivalent(
            new[] { "users:get", "users:post", "users:put", "users:delete", "roles:get", "roles:post", "roles:put", "roles:delete" },
            role.Permissions.Select(permission => $"{permission.Resource}:{permission.Method}").ToArray());

        // No legacy app may manage users.
        Assert.IsFalse(await context.Set<ApiKeyPermission>()
            .AnyAsync(permission => permission.Resource == "users" || permission.Resource == "roles"));
    }

    [TestMethod]
    public async Task AddingTheOriginalReferenceKeepsExistingOrdersAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new CargoHubDbContext(
            new DbContextOptionsBuilder<CargoHubDbContext>().UseSqlite(connection).Options);
        IMigrator migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync("AddQueryIndexes");
        List<string> before = await ReadOrdersAsync(connection);
        Assert.AreEqual(4854, before.Count);

        await migrator.MigrateAsync("AddOrderOriginalReference");
        CollectionAssert.AreEqual(before, await ReadOrdersAsync(connection));
        Assert.IsFalse(await context.Orders.AnyAsync(order => order.OriginalReference != null));
        Assert.AreEqual(26498, await context.OrderItems.CountAsync());

        // 854 order numbers are used by two different orders; #86 renumbers those.
        Assert.AreEqual(854, await context.Orders.GroupBy(order => order.Reference).CountAsync(group => group.Count() > 1));

        await migrator.MigrateAsync("AddQueryIndexes");
        CollectionAssert.AreEqual(before, await ReadOrdersAsync(connection));
        Assert.AreEqual(26498, await context.OrderItems.CountAsync());
    }

    private static async Task<List<string>> ReadOrdersAsync(SqliteConnection connection)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, client_id, order_date, request_date, reference, customer_po_number, order_status,
                   shipping_notes, warehouse_id, ship_to_client_id, bill_to_client_id, created_at, updated_at
            FROM Orders ORDER BY id
            """;
        var rows = new List<string>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(reader.GetValue)));
        }

        return rows;
    }

    private static async Task<ServiceProvider> MigrateAsync(SqliteConnection connection)
    {
        ServiceProvider services = new ServiceCollection()
            .AddDbContext<CargoHubDbContext>(options => options.UseSqlite(connection))
            .BuildServiceProvider();

        await services.ApplyMigrationsAsync();
        return services;
    }
}
