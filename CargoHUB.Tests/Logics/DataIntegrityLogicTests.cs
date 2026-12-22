using CargoHUB.Datasource;
using CargoHUB.Logics;
using CargoHUB.Models;
using CargoHUB.Security;
using CargoHUB.Tests.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Logics;

[TestClass]
public sealed class DataIntegrityLogicTests : DatabaseTest
{
    private RecordingLogger<DataIntegrityLogic> _logger = null!;

    protected override void SeedDatabase()
    {
        _logger = new RecordingLogger<DataIntegrityLogic>();
        SeedCatalogItems(1, 2);
        // Keep baseline catalog items consistent with case_size/order_multiple rules so unrelated
        // tests start from a completely clean database.
        foreach (Item seededItem in Context.Items)
        {
            seededItem.MinPurchaseQty = 1;
            seededItem.CaseSize = 1;
            seededItem.OrderMultiple = 1;
        }

        Context.ItemTypes.Add(TestData.CreateItemType(1));
        Context.Suppliers.Add(TestData.CreateSupplier(1));
        Context.Clients.AddRange(TestData.CreateClient(1), TestData.CreateClient(2));
        Context.Warehouses.Add(TestData.CreateWarehouse(1));
        Context.Locations.AddRange(
            TestData.CreateLocation(1, warehouseId: 1, name: "Zone A Aisle 1 Rack 1 Bin 1"),
            TestData.CreateLocation(2, warehouseId: 1, name: "Zone A Aisle 1 Rack 1 Bin 2"));
        Context.Locations.Find(2)!.Code = "TST-A01-R1-B2";
        Context.SaveChanges();
    }

    [TestMethod]
    public void CleanDatabaseProducesNoFindingsAndNoChanges()
    {
        Order order = TestData.CreateOrder(1, clientId: 1, warehouseId: 1, TestData.CreateOrderItem(1, 2));
        order.Reference = "ORD-000001";
        Context.Orders.Add(order);
        Context.SaveChanges();

        var logic = new DataIntegrityLogic(Context, _logger);
        DataIntegrityReport report = logic.InspectAndRepair(new DataIntegrityRepairOptions { DryRun = false });

        Assert.AreEqual(0, report.TotalDetected);
        Assert.IsFalse(report.HasChanges);
        Assert.AreEqual(0, report.GetArchiveCandidates().Count);
        Assert.AreEqual(0, _logger.Messages.Count);
        Assert.IsNull(Context.Orders.Find(1)!.OriginalReference);
    }

    [TestMethod]
    public void DuplicateOrderReferenceIsRepairedIdempotentlyAndPreservesRelations()
    {
        Order first = TestData.CreateOrder(1, clientId: 1, warehouseId: 1, TestData.CreateOrderItem(1, 2));
        first.Reference = "ORD-000001";
        Order second = TestData.CreateOrder(4001, clientId: 2, warehouseId: 1, TestData.CreateOrderItem(2, 5));
        second.Reference = "ORD-000001";
        second.CustomerPoNumber = "PO-SECOND";
        Context.Orders.AddRange(first, second);
        Context.Shipments.Add(TestData.CreateShipment(10, orderId: 4001, TestData.CreateShipmentItem(2, 5)));
        Context.SaveChanges();

        var logic = new DataIntegrityLogic(Context, _logger);

        DataIntegrityReport dryRun = logic.InspectAndRepair(new DataIntegrityRepairOptions { DryRun = true });
        Assert.AreEqual(1, dryRun.TotalDetected);
        Assert.IsFalse(dryRun.HasChanges);
        Assert.AreEqual("ORD-000001", Context.Orders.Find(4001)!.Reference);

        DataIntegrityReport repair = logic.InspectAndRepair(new DataIntegrityRepairOptions { DryRun = false });
        Assert.AreEqual(1, repair.RepairedCount);
        Assert.IsTrue(repair.HasChanges);

        // Clear ChangeTracker so assertions prove SaveChanges() persisted to SQLite.
        Context.ChangeTracker.Clear();

        Order repairedFirst = Context.Orders.Find(1)!;
        Order repairedSecond = Context.Orders.Find(4001)!;
        Assert.AreEqual("ORD-000001", repairedFirst.Reference);
        Assert.IsNull(repairedFirst.OriginalReference);
        Assert.AreEqual("ORD-004001", repairedSecond.Reference);
        Assert.AreEqual("ORD-000001", repairedSecond.OriginalReference);
        Assert.AreEqual(1, Context.OrderItems.Count(item => item.OrderId == 4001));
        Assert.AreEqual(1, Context.Shipments.Count(shipment => shipment.OrderId == 4001));

        DataIntegrityFinding finding = repair.Findings.Single();
        Assert.AreEqual("DUP_ORDER_REFERENCE", finding.RuleCode);
        Assert.AreEqual(DataIntegrityAction.Repaired, finding.Action);
        Assert.AreEqual("order_items=1, shipments=1", finding.PreservedRelations);
        Assert.IsTrue(_logger.Messages.Any(message =>
            message.Contains("DUP_ORDER_REFERENCE", StringComparison.Ordinal)
            && message.Contains("ORD-004001", StringComparison.Ordinal)
            && message.Contains("order_items=1, shipments=1", StringComparison.Ordinal)));

        // Second run must be a no-op (idempotent).
        Context.ChangeTracker.Clear();
        DataIntegrityReport secondRun = logic.InspectAndRepair(new DataIntegrityRepairOptions { DryRun = false });
        Assert.AreEqual(0, secondRun.TotalDetected);
        Assert.IsFalse(secondRun.HasChanges);
    }

    [TestMethod]
    public void DuplicateOrderReferenceIsSkippedWhenTargetReferenceAlreadyExists()
    {
        Order first = TestData.CreateOrder(1, clientId: 1, warehouseId: 1);
        first.Reference = "ORD-000001";
        first.CustomerPoNumber = "PO-1";
        Order second = TestData.CreateOrder(4001, clientId: 2, warehouseId: 1);
        second.Reference = "ORD-000001";
        second.CustomerPoNumber = "PO-2";
        Order blocker = TestData.CreateOrder(5000, clientId: 1, warehouseId: 1);
        blocker.Reference = "ORD-004001";
        blocker.CustomerPoNumber = "PO-3";
        Context.Orders.AddRange(first, second, blocker);
        Context.SaveChanges();

        var logic = new DataIntegrityLogic(Context, _logger);
        DataIntegrityReport report = logic.InspectAndRepair(new DataIntegrityRepairOptions { DryRun = false });

        Assert.AreEqual(0, report.RepairedCount);
        Assert.AreEqual(1, report.SkippedCount);
        Assert.IsFalse(report.HasChanges);
        Assert.AreEqual("ORD-000001", Context.Orders.Find(4001)!.Reference);
        Assert.IsNull(Context.Orders.Find(4001)!.OriginalReference);
    }

    [TestMethod]
    public void ZipCodesAreNormalizedWithoutLoggingDecryptedPersonalData()
    {
        Client client = Context.Clients.Find(1)!;
        client.ZipCode = "3011ab";
        client.ContactEmail = "secret.person@example.com";
        Supplier supplier = Context.Suppliers.Find(1)!;
        supplier.ZipCode = "1234CD";
        Context.SaveChanges();

        var logic = new DataIntegrityLogic(Context, _logger);
        DataIntegrityReport repair = logic.InspectAndRepair(new DataIntegrityRepairOptions { DryRun = false });

        Assert.AreEqual(2, repair.RepairedCount);
        Context.ChangeTracker.Clear();
        Assert.AreEqual("3011 AB", Context.Clients.Find(1)!.ZipCode);
        Assert.AreEqual("1234 CD", Context.Suppliers.Find(1)!.ZipCode);

        string combinedOutput = string.Join(" ", _logger.Messages)
            + string.Join(" ", repair.Findings.Select(f => $"{f.Reason} {f.Outcome}"));
        Assert.IsFalse(combinedOutput.Contains("3011ab", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(combinedOutput.Contains("3011 AB", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(combinedOutput.Contains("1234CD", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(combinedOutput.Contains("secret.person@example.com", StringComparison.OrdinalIgnoreCase));

        // Second run must be a no-op (idempotent).
        Context.ChangeTracker.Clear();
        DataIntegrityReport secondRun = logic.InspectAndRepair(new DataIntegrityRepairOptions { DryRun = false });
        Assert.AreEqual(0, secondRun.TotalDetected);
        Assert.IsFalse(secondRun.HasChanges);
    }

    [TestMethod]
    public void DuplicateLocationCodeIsFlaggedForArchivingWithoutDeletingRelations()
    {
        Location duplicate = TestData.CreateLocation(117, warehouseId: 1, name: "Zone A Aisle 1 Rack 1 Bin 1");
        duplicate.Code = "TST-A01-R1-B1";
        Context.Locations.Add(duplicate);
        Context.Inventories.AddRange(
            new Inventory { ItemId = 1, LocationId = 1, QuantityOnHand = 10 },
            new Inventory { ItemId = 2, LocationId = 117, QuantityOnHand = 25 });
        Context.Transfers.Add(TestData.CreateTransfer(1, fromLocationId: 117, toLocationId: 2, TestData.CreateItem(2, 5)));
        Context.SaveChanges();

        var logic = new DataIntegrityLogic(Context, _logger);
        DataIntegrityReport report = logic.InspectAndRepair(new DataIntegrityRepairOptions { DryRun = false });

        Assert.IsFalse(report.HasChanges);
        Assert.AreEqual(1, report.FlaggedCount);
        Assert.AreEqual(2, Context.Locations.Count(location => location.Code == "TST-A01-R1-B1"));
        Assert.IsNotNull(Context.Inventories.Find(2, 117));
        Assert.IsNotNull(Context.Transfers.Find(1));

        DataIntegrityFinding flagged = report.GetArchiveCandidates().Single();
        Assert.AreEqual("DUP_LOCATION_CODE", flagged.RuleCode);
        Assert.AreEqual("Locations", flagged.Entity);
        Assert.AreEqual("117", flagged.RecordKey);
        StringAssert.Contains(flagged.Reason, "inventory item overlap: 0");
        StringAssert.Contains(flagged.PreservedRelations!, "inventory_rows=1, transfers_from=1, transfers_to=0");
    }

    [TestMethod]
    public void UnrepairableCorruptRecordsAreFlaggedAndNeverDeletedOrLeakEmail()
    {
        Client invalidClient = Context.Clients.Find(2)!;
        invalidClient.ContactEmail = "secret-invalid-email";

        Order orphanOrder = TestData.CreateOrder(99, clientId: 999, warehouseId: 1, TestData.CreateOrderItem(1, 0, -5m));
        orphanOrder.Reference = "ORD-000099";
        orphanOrder.CustomerPoNumber = "PO-000099";
        orphanOrder.RequestDate = orphanOrder.OrderDate.AddDays(-2);
        Context.Orders.Add(orphanOrder);
        Context.Inventories.Add(new Inventory { ItemId = 1, LocationId = 1, QuantityOnHand = -3 });
        Context.SaveChanges();

        var logic = new DataIntegrityLogic(Context, _logger);
        DataIntegrityReport report = logic.InspectAndRepair(new DataIntegrityRepairOptions { DryRun = false });

        Assert.IsNotNull(Context.Orders.Find(99));
        Assert.IsNotNull(Context.Inventories.Find(1, 1));
        Assert.IsFalse(report.HasChanges);

        List<string> rules = report.GetArchiveCandidates().Select(finding => finding.RuleCode).Distinct().ToList();
        CollectionAssert.Contains(rules, "INVALID_EMAIL");
        CollectionAssert.Contains(rules, "ORPHAN_REFERENCE");
        CollectionAssert.Contains(rules, "INVALID_AMOUNT");
        CollectionAssert.Contains(rules, "NEGATIVE_QUANTITY");
        CollectionAssert.Contains(rules, "INVALID_DATE_RANGE");

        string allLogs = string.Join(" ", _logger.Messages);
        Assert.IsFalse(allLogs.Contains("secret-invalid-email", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public void LegacyBusinessRuleInconsistenciesAreReportedAsWarningsWithoutMutation()
    {
        Context.Suppliers.Add(TestData.CreateSupplier(2, name: "Second Supplier"));
        Context.Suppliers.Find(2)!.Code = "SUP-TEST-2";
        Item item = Context.Items.Find(1)!;
        item.PackagingType = "None";
        item.CaseSize = 12;
        item.MinPurchaseQty = 1;
        item.OrderMultiple = 6;

        Order order1 = TestData.CreateOrder(10, clientId: 1, warehouseId: 1);
        order1.Reference = "ORD-000010";
        order1.CustomerPoNumber = "PO-SHARED";
        order1.OrderStatus = "Shipped";
        Order order2 = TestData.CreateOrder(11, clientId: 2, warehouseId: 1);
        order2.Reference = "ORD-000011";
        order2.CustomerPoNumber = "PO-SHARED";
        order2.OrderStatus = "Pending";
        Context.Orders.AddRange(order1, order2);
        Shipment delivered = TestData.CreateShipment(20, orderId: 11);
        delivered.ShipmentStatus = "Delivered";
        Shipment transit = TestData.CreateShipment(21, orderId: 11);
        transit.Reference = "SHP-TEST-2";
        transit.ShipmentStatus = "Transit";
        Context.Shipments.AddRange(delivered, transit);
        Context.SaveChanges();

        var logic = new DataIntegrityLogic(Context, _logger);
        DataIntegrityReport report = logic.InspectAndRepair(new DataIntegrityRepairOptions { DryRun = false });

        Assert.IsFalse(report.HasChanges);
        Assert.AreEqual(0, report.FlaggedCount);
        Assert.AreEqual("Shipped", Context.Orders.Find(10)!.OrderStatus);
        Assert.AreEqual("Pending", Context.Orders.Find(11)!.OrderStatus);

        List<string> warningRules = report.Findings
            .Where(finding => finding.Category == DataIntegrityCategory.Warning)
            .Select(finding => finding.RuleCode)
            .ToList();
        CollectionAssert.Contains(warningRules, "DUP_SUPPLIER_REFERENCE");
        CollectionAssert.Contains(warningRules, "DUP_CUSTOMER_PO_NUMBER");
        CollectionAssert.Contains(warningRules, "ITEM_PACKAGING_MISMATCH");
        CollectionAssert.Contains(warningRules, "ITEM_MIN_QTY_CASE_SIZE");
        CollectionAssert.Contains(warningRules, "ITEM_MIN_QTY_ORDER_MULTIPLE");
        CollectionAssert.Contains(warningRules, "ITEM_ORDER_MULTIPLE_CASE_SIZE");
        CollectionAssert.Contains(warningRules, "ORDER_SHIPPED_WITHOUT_OUTGOING");
        CollectionAssert.Contains(warningRules, "ORDER_PENDING_WITH_OUTGOING_DELIVERED");
        CollectionAssert.Contains(warningRules, "ORDER_PENDING_WITH_OUTGOING_TRANSIT");
    }

    [TestMethod]
    public async Task ServiceProviderExtensionDefaultsToDryRunAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        using ServiceProvider services = new ServiceCollection()
            .AddDbContext<CargoHubDbContext>(options => options.UseSqlite(connection))
            .BuildServiceProvider();

        await using (AsyncServiceScope seedScope = services.CreateAsyncScope())
        {
            CargoHubDbContext seedContext = seedScope.ServiceProvider.GetRequiredService<CargoHubDbContext>();
            await seedContext.Database.EnsureCreatedAsync();
            seedContext.Clients.AddRange(TestData.CreateClient(1), TestData.CreateClient(2));
            seedContext.Warehouses.Add(TestData.CreateWarehouse(1));
            Order first = TestData.CreateOrder(1, clientId: 1, warehouseId: 1);
            first.Reference = "ORD-000001";
            first.CustomerPoNumber = "PO-A";
            Order second = TestData.CreateOrder(2, clientId: 2, warehouseId: 1);
            second.Reference = "ORD-000001";
            second.CustomerPoNumber = "PO-B";
            seedContext.Orders.AddRange(first, second);
            await seedContext.SaveChangesAsync();
        }

        DataIntegrityReport report = await services.RunDataIntegrityCheckAsync();

        Assert.IsTrue(report.DryRun);
        Assert.IsFalse(report.HasChanges);
        Assert.AreEqual(1, report.TotalDetected);

        await using AsyncServiceScope verifyScope = services.CreateAsyncScope();
        CargoHubDbContext verifyContext = verifyScope.ServiceProvider.GetRequiredService<CargoHubDbContext>();
        Assert.AreEqual("ORD-000001", (await verifyContext.Orders.FindAsync(2))!.Reference);
    }

    [TestMethod]
    public void DuplicateOrderReferenceMatchesCaseAndWhitespaceAndCountsShipToBillTo()
    {
        Order first = TestData.CreateOrder(1, clientId: 1, warehouseId: 1);
        first.Reference = "ORD-000001";
        first.CustomerPoNumber = "PO-1";
        Order second = TestData.CreateOrder(4001, clientId: 1, warehouseId: 1);
        second.Reference = " ord-000001 ";
        second.CustomerPoNumber = "PO-2";
        second.ShipToClientId = 2;
        second.BillToClientId = 2;
        Order blocker = TestData.CreateOrder(5000, clientId: 1, warehouseId: 1);
        blocker.Reference = "ord-004001";
        blocker.CustomerPoNumber = "PO-3";
        Context.Orders.AddRange(first, second, blocker);

        Client shipToOnly = Context.Clients.Find(2)!;
        shipToOnly.ZipCode = "3011ab";
        Context.SaveChanges();

        var logic = new DataIntegrityLogic(Context, _logger);
        DataIntegrityReport report = logic.InspectAndRepair(new DataIntegrityRepairOptions { DryRun = false });

        DataIntegrityFinding dupOrder = report.Findings.Single(f => f.RuleCode == "DUP_ORDER_REFERENCE");
        Assert.AreEqual(DataIntegrityAction.Skipped, dupOrder.Action);

        DataIntegrityFinding zipFinding = report.Findings.Single(f => f.RuleCode == "ZIP_CODE_FORMAT" && f.Entity == "Clients");
        Assert.AreEqual("orders=1", zipFinding.PreservedRelations);
    }

    [TestMethod]
    public void MissingShipmentDateAndDirtyChangeTrackerAreHandledSafely()
    {
        Shipment missingDate = TestData.CreateShipment(50, orderId: null);
        missingDate.ShipmentDate = default;
        Context.Shipments.Add(missingDate);
        Context.SaveChanges();

        var logic = new DataIntegrityLogic(Context, _logger);
        DataIntegrityReport report = logic.InspectAndRepair(new DataIntegrityRepairOptions { DryRun = true });
        Assert.IsTrue(report.GetArchiveCandidates().Any(f => f.RuleCode == "INVALID_DATE_RANGE" && f.Entity == "Shipments" && f.RecordKey == "50"));

        Client dirty = Context.Clients.Find(1)!;
        dirty.Name = "Uncommitted Name";
        Assert.ThrowsException<InvalidOperationException>(() => logic.InspectAndRepair(new DataIntegrityRepairOptions { DryRun = true }));
        Context.ChangeTracker.Clear();
    }

    [TestMethod]
    public async Task EncryptedDatabasePreservesCiphertextAndFlagsCorruptCiphertextWithoutCrashingAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        using ServiceProvider services = new ServiceCollection()
            .AddDbContext<CargoHubDbContext>(options => options.UseSqlite(connection))
            .BuildServiceProvider();

        await using (AsyncServiceScope seedScope = services.CreateAsyncScope())
        {
            CargoHubDbContext db = seedScope.ServiceProvider.GetRequiredService<CargoHubDbContext>();
            await db.Database.EnsureCreatedAsync();
            Client c = TestData.CreateClient(1);
            c.ZipCode = "3011ab";
            c.ContactEmail = "enc.person@example.com";
            db.Clients.Add(c);
            await db.SaveChangesAsync();
        }

        DataIntegrityReport report = await services.RunDataIntegrityCheckAsync(new DataIntegrityRepairOptions { DryRun = false });
        Assert.AreEqual(1, report.RepairedCount);

        await using (var checkCmd = connection.CreateCommand())
        {
            checkCmd.CommandText = "SELECT zip_code, contact_email FROM Clients WHERE id = 1";
            await using var reader = await checkCmd.ExecuteReaderAsync();
            Assert.IsTrue(await reader.ReadAsync());
            string rawZip = reader.GetString(0);
            string rawEmail = reader.GetString(1);
            Assert.IsTrue(PersonalDataCipher.IsEncrypted(rawZip), "Repaired zip_code must remain encrypted.");
            Assert.IsTrue(PersonalDataCipher.IsEncrypted(rawEmail), "Sibling contact_email must remain encrypted.");
            Assert.AreEqual("3011 AB", PersonalDataCipher.Decrypt(rawZip));
            Assert.AreEqual("enc.person@example.com", PersonalDataCipher.Decrypt(rawEmail));
        }

        // Corrupt a single ciphertext value directly in SQLite and verify the check flags it instead of crashing.
        await using (var corruptCmd = connection.CreateCommand())
        {
            corruptCmd.CommandText = "UPDATE Clients SET contact_email = 'enc:v1:not-valid-base64!!!' WHERE id = 1";
            await corruptCmd.ExecuteNonQueryAsync();
        }

        DataIntegrityReport corruptReport = await services.RunDataIntegrityCheckAsync(new DataIntegrityRepairOptions { DryRun = true });
        Assert.IsTrue(corruptReport.GetArchiveCandidates().Any(f => f.RuleCode == "CORRUPT_CIPHERTEXT" && f.Entity == "Clients" && f.RecordKey == "1"));
        Assert.IsFalse(corruptReport.Findings.Any(f => f.RuleCode == "ORPHAN_REFERENCE"), "Raw ID fallback must prevent false orphans.");
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
