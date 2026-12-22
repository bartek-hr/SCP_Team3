using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using CargoHUB.Datasource;
using CargoHUB.Models;
using CargoHUB.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CargoHUB.Logics;

// Detects corrupt or inconsistent records based on the anomalies observed in legacy/data
// plus defensive integrity checks for rows written before API validation (#73, #84).
// Never deletes rows silently and never logs decrypted personal data.
public sealed class DataIntegrityLogic(
    CargoHubDbContext dbContext,
    ILogger<DataIntegrityLogic>? logger = null)
{
    private static readonly Regex DutchZipCodeRegex = new(
        @"^(\d{4})\s*([A-Za-z]{2})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly EmailAddressAttribute EmailValidator = new();

    public DataIntegrityReport InspectAndRepair(DataIntegrityRepairOptions? options = null)
    {
        options ??= new DataIntegrityRepairOptions();
        if (dbContext.ChangeTracker.HasChanges())
        {
            throw new InvalidOperationException(
                "DataIntegrityLogic requires a clean ChangeTracker without pending tracked edits.");
        }

        DateTime now = DateTime.UtcNow;
        var findings = new List<DataIntegrityFinding>();
        bool modified = false;

        // Pre-scan encrypted personal-data columns before EF materialization so one corrupt
        // ciphertext or unexpected SQL NULL flags the bad row for #85 instead of crashing the run.
        bool trackOrders = !options.DryRun && options.RepairDuplicateOrderReferences;
        bool trackZipEntities = !options.DryRun && options.NormalizeZipCodes;

        bool hasCorruptClients = PreScanEncryptedTable(
            dbContext,
            "Clients",
            ["address", "zip_code", "contact_name", "contact_phone", "contact_email"],
            findings);
        bool hasCorruptSuppliers = PreScanEncryptedTable(
            dbContext,
            "Suppliers",
            ["address", "zip_code", "contact_name", "phone_number"],
            findings);

        // Preload each table once and derive ID lookup sets from memory (no duplicate SELECT id queries).
        List<Order> orders = (trackOrders ? dbContext.Orders : dbContext.Orders.AsNoTracking()).ToList();
        List<OrderItem> orderItems = dbContext.OrderItems.AsNoTracking().ToList();
        List<Shipment> shipments = dbContext.Shipments.AsNoTracking().ToList();
        List<ShipmentItem> shipmentItems = dbContext.ShipmentItems.AsNoTracking().ToList();
        List<Transfer> transfers = dbContext.Transfers.AsNoTracking().ToList();
        List<TransferItem> transferItems = dbContext.TransferItems.AsNoTracking().ToList();
        List<Inventory> inventories = dbContext.Inventories.AsNoTracking().ToList();
        List<Location> locations = dbContext.Locations.AsNoTracking().ToList();
        List<Item> items = dbContext.Items.AsNoTracking().ToList();
        List<ItemLine> itemLines = dbContext.ItemLines.AsNoTracking().ToList();
        List<ItemGroup> itemGroups = dbContext.ItemGroups.AsNoTracking().ToList();
        List<ItemType> itemTypes = dbContext.ItemTypes.AsNoTracking().ToList();
        List<Client> clients = hasCorruptClients
            ? []
            : (trackZipEntities ? dbContext.Clients : dbContext.Clients.AsNoTracking()).ToList();
        List<Supplier> suppliers = hasCorruptSuppliers
            ? []
            : (trackZipEntities ? dbContext.Suppliers : dbContext.Suppliers.AsNoTracking()).ToList();
        List<Warehouse> warehouses = (trackZipEntities ? dbContext.Warehouses : dbContext.Warehouses.AsNoTracking()).ToList();

        HashSet<int> warehouseIds = warehouses.Select(row => row.Id).ToHashSet();
        HashSet<int> locationIds = locations.Select(row => row.Id).ToHashSet();
        HashSet<int> itemIds = items.Select(row => row.Id).ToHashSet();
        HashSet<int> itemLineIds = itemLines.Select(row => row.Id).ToHashSet();
        HashSet<int> itemGroupIds = itemGroups.Select(row => row.Id).ToHashSet();
        HashSet<int> itemTypeIds = itemTypes.Select(row => row.Id).ToHashSet();
        HashSet<int> supplierIds = hasCorruptSuppliers
            ? LoadIdsRaw(dbContext, "Suppliers")
            : suppliers.Select(row => row.Id).ToHashSet();
        HashSet<int> clientIds = hasCorruptClients
            ? LoadIdsRaw(dbContext, "Clients")
            : clients.Select(row => row.Id).ToHashSet();
        HashSet<int> orderIds = orders.Select(row => row.Id).ToHashSet();
        HashSet<int> shipmentIds = shipments.Select(row => row.Id).ToHashSet();
        HashSet<int> transferIds = transfers.Select(row => row.Id).ToHashSet();

        Dictionary<int, int> orderItemCounts = CountBy(orderItems, item => item.OrderId);
        Dictionary<int, int> shipmentItemCounts = CountBy(shipmentItems, item => item.ShipmentId);
        Dictionary<int, int> transferItemCounts = CountBy(transferItems, item => item.TransferId);
        Dictionary<int, List<Shipment>> shipmentsByOrder = shipments
            .Where(shipment => shipment.OrderId.HasValue)
            .GroupBy(shipment => shipment.OrderId!.Value)
            .ToDictionary(group => group.Key, group => group.ToList());
        Dictionary<int, HashSet<int>> inventoryItemsByLocation = inventories
            .GroupBy(inventory => inventory.LocationId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(inventory => inventory.ItemId).ToHashSet());
        Dictionary<int, int> transfersFromLocation = CountBy(transfers, transfer => transfer.FromLocationId);
        Dictionary<int, int> transfersToLocation = CountBy(transfers, transfer => transfer.ToLocationId);
        Dictionary<int, int> ordersByClient = CountDistinctOrdersByClient(orders);
        Dictionary<int, int> ordersByWarehouse = CountBy(orders, order => order.WarehouseId);
        Dictionary<int, int> itemsBySupplier = CountBy(items, item => item.SupplierId);
        Dictionary<int, int> locationsByWarehouse = CountBy(locations, location => location.WarehouseId);
        Dictionary<int, int> inventoryRowsByItem = CountBy(inventories, inv => inv.ItemId);
        Dictionary<int, int> orderItemsByItem = CountBy(orderItems, item => item.ItemId);
        Dictionary<int, int> shipmentItemsByItem = CountBy(shipmentItems, item => item.ItemId);
        Dictionary<int, int> transferItemsByItem = CountBy(transferItems, item => item.ItemId);

        // 1. Repairable anomalies found in legacy/data.
        if (options.RepairDuplicateOrderReferences)
        {
            modified |= RepairDuplicateOrderReferences(
                orders, orderItemCounts, shipmentsByOrder, options.DryRun, now, findings);
        }

        if (options.NormalizeZipCodes)
        {
            modified |= NormalizeClientZipCodes(clients, ordersByClient, options.DryRun, now, findings);
            modified |= NormalizeSupplierZipCodes(suppliers, itemsBySupplier, options.DryRun, now, findings);
            modified |= NormalizeWarehouseZipCodes(warehouses, locationsByWarehouse, ordersByWarehouse, options.DryRun, now, findings);
        }

        // 2. Unrepairable anomalies found in legacy/data (flag for PO review / archiving #85).
        CheckDuplicateLocations(
            locations, inventoryItemsByLocation, transfersFromLocation, transfersToLocation, findings);

        // 3. Defensive unrepairable checks (0 occurrences in legacy/data, possible in live DB).
        CheckOrphanReferences(
            locations, inventories, items, orders, orderItems, shipments, shipmentItems, transfers, transferItems,
            warehouseIds, locationIds, itemIds, itemLineIds, itemGroupIds, itemTypeIds, supplierIds, clientIds,
            orderIds, shipmentIds, transferIds,
            orderItemCounts, shipmentItemCounts, transferItemCounts, shipmentsByOrder,
            inventoryItemsByLocation, transfersFromLocation, transfersToLocation,
            inventoryRowsByItem, orderItemsByItem, shipmentItemsByItem, transferItemsByItem, findings);
        CheckNumericRanges(inventories, items, orderItems, shipmentItems, transferItems, findings);
        CheckOrderDates(orders, orderItemCounts, shipmentsByOrder, findings);
        CheckShipmentDates(shipments, shipmentItemCounts, findings);
        CheckSelfTransfers(transfers, transferItemCounts, findings);
        CheckRequiredFieldsAndEmails(
            clients, suppliers, warehouses, locations, items, itemLines, itemGroups, itemTypes,
            orders, shipments, transfers,
            ordersByClient, ordersByWarehouse, itemsBySupplier, locationsByWarehouse,
            inventoryItemsByLocation, transfersFromLocation, transfersToLocation,
            inventoryRowsByItem, orderItemsByItem, shipmentItemsByItem, transferItemsByItem,
            orderItemCounts, shipmentsByOrder, shipmentItemCounts, transferItemCounts, findings);

        // 4. Non-destructive warnings for PO review (observed in legacy/data; must not be auto-edited).
        if (options.IncludeWarnings)
        {
            CheckDuplicateSupplierReferences(suppliers, itemsBySupplier, findings);
            CheckDuplicateCustomerPoNumbers(orders, orderItemCounts, shipmentsByOrder, findings);
            CheckItemLogisticsConsistency(items, findings);
            CheckOrderShipmentConsistency(orders, shipmentsByOrder, findings);
        }

        if (!options.DryRun && modified)
        {
            dbContext.SaveChanges();
        }

        foreach (DataIntegrityFinding finding in findings)
        {
            LogFinding(finding);
        }

        return new DataIntegrityReport(now, options.DryRun, findings);
    }

    private static bool RepairDuplicateOrderReferences(
        List<Order> orders,
        Dictionary<int, int> orderItemCounts,
        Dictionary<int, List<Shipment>> shipmentsByOrder,
        bool dryRun,
        DateTime now,
        List<DataIntegrityFinding> findings)
    {
        bool modified = false;
        HashSet<string> usedReferences = orders
            .Where(order => !string.IsNullOrWhiteSpace(order.Reference))
            .Select(order => order.Reference.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        IEnumerable<IGrouping<string, Order>> duplicateGroups = orders
            .Where(order => !string.IsNullOrWhiteSpace(order.Reference))
            .GroupBy(order => order.Reference.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1);

        foreach (IGrouping<string, Order> group in duplicateGroups)
        {
            List<Order> ordered = group.OrderBy(order => order.Id).ToList();
            Order primary = ordered[0];

            for (int index = 1; index < ordered.Count; index++)
            {
                Order duplicate = ordered[index];
                string oldReference = duplicate.Reference;
                string targetReference = $"ORD-{duplicate.Id:D6}";
                string relations = FormatOrderRelations(duplicate.Id, orderItemCounts, shipmentsByOrder);
                string reason = $"Duplicate order reference '{oldReference}' (conflicts with order {primary.Id}).";

                if (usedReferences.Contains(targetReference))
                {
                    findings.Add(new DataIntegrityFinding(
                        "DUP_ORDER_REFERENCE",
                        "Orders",
                        Key(duplicate.Id),
                        DataIntegrityCategory.Repairable,
                        DataIntegrityAction.Skipped,
                        reason,
                        $"Target reference '{targetReference}' is already in use; order left unchanged for PO review.",
                        relations));
                    continue;
                }

                if (dryRun)
                {
                    findings.Add(new DataIntegrityFinding(
                        "DUP_ORDER_REFERENCE",
                        "Orders",
                        Key(duplicate.Id),
                        DataIntegrityCategory.Repairable,
                        DataIntegrityAction.Detected,
                        reason,
                        $"Dry run: would renumber '{oldReference}' to '{targetReference}' and preserve original_reference.",
                        relations));
                    continue;
                }

                duplicate.OriginalReference ??= oldReference;
                duplicate.Reference = targetReference;
                duplicate.UpdatedAt = now;
                usedReferences.Add(targetReference);
                modified = true;

                findings.Add(new DataIntegrityFinding(
                    "DUP_ORDER_REFERENCE",
                    "Orders",
                    Key(duplicate.Id),
                    DataIntegrityCategory.Repairable,
                    DataIntegrityAction.Repaired,
                    reason,
                    $"Renumbered '{oldReference}' to '{targetReference}'; original_reference preserved.",
                    relations));
            }
        }

        return modified;
    }

    private static bool NormalizeClientZipCodes(
        List<Client> clients,
        Dictionary<int, int> ordersByClient,
        bool dryRun,
        DateTime now,
        List<DataIntegrityFinding> findings)
    {
        bool modified = false;
        foreach (Client client in clients)
        {
            if (TryNormalizeZipCode(client.ZipCode, out string normalized))
            {
                string relations = $"orders={ordersByClient.GetValueOrDefault(client.Id)}";
                if (dryRun)
                {
                    AddZipDryRun("Clients", client.Id, relations, findings);
                    continue;
                }

                client.ZipCode = normalized;
                client.UpdatedAt = now;
                modified = true;
                AddZipRepaired("Clients", client.Id, relations, findings);
            }
        }

        return modified;
    }

    private static bool NormalizeSupplierZipCodes(
        List<Supplier> suppliers,
        Dictionary<int, int> itemsBySupplier,
        bool dryRun,
        DateTime now,
        List<DataIntegrityFinding> findings)
    {
        bool modified = false;
        foreach (Supplier supplier in suppliers)
        {
            if (TryNormalizeZipCode(supplier.ZipCode, out string normalized))
            {
                string relations = $"items={itemsBySupplier.GetValueOrDefault(supplier.Id)}";
                if (dryRun)
                {
                    AddZipDryRun("Suppliers", supplier.Id, relations, findings);
                    continue;
                }

                supplier.ZipCode = normalized;
                supplier.UpdatedAt = now;
                modified = true;
                AddZipRepaired("Suppliers", supplier.Id, relations, findings);
            }
        }

        return modified;
    }

    private static bool NormalizeWarehouseZipCodes(
        List<Warehouse> warehouses,
        Dictionary<int, int> locationsByWarehouse,
        Dictionary<int, int> ordersByWarehouse,
        bool dryRun,
        DateTime now,
        List<DataIntegrityFinding> findings)
    {
        bool modified = false;
        foreach (Warehouse warehouse in warehouses)
        {
            if (TryNormalizeZipCode(warehouse.ZipCode, out string normalized))
            {
                string relations = $"locations={locationsByWarehouse.GetValueOrDefault(warehouse.Id)}, orders={ordersByWarehouse.GetValueOrDefault(warehouse.Id)}";
                if (dryRun)
                {
                    AddZipDryRun("Warehouses", warehouse.Id, relations, findings);
                    continue;
                }

                warehouse.ZipCode = normalized;
                warehouse.UpdatedAt = now;
                modified = true;
                AddZipRepaired("Warehouses", warehouse.Id, relations, findings);
            }
        }

        return modified;
    }

    private static bool TryNormalizeZipCode(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        Match match = DutchZipCodeRegex.Match(value.Trim());
        if (!match.Success)
        {
            return false;
        }

        string candidate = $"{match.Groups[1].Value} {match.Groups[2].Value.ToUpperInvariant()}";
        if (string.Equals(value, candidate, StringComparison.Ordinal))
        {
            return false;
        }

        normalized = candidate;
        return true;
    }

    private static void AddZipDryRun(string entity, int id, string relations, List<DataIntegrityFinding> findings) =>
        findings.Add(new DataIntegrityFinding(
            "ZIP_CODE_FORMAT",
            entity,
            Key(id),
            DataIntegrityCategory.Repairable,
            DataIntegrityAction.Detected,
            "Field 'zip_code' does not follow canonical 'NNNN AA' format (value redacted).",
            "Dry run: would normalize Dutch postal code format to 'NNNN AA' (value redacted).",
            relations));

    private static void AddZipRepaired(string entity, int id, string relations, List<DataIntegrityFinding> findings) =>
        findings.Add(new DataIntegrityFinding(
            "ZIP_CODE_FORMAT",
            entity,
            Key(id),
            DataIntegrityCategory.Repairable,
            DataIntegrityAction.Repaired,
            "Field 'zip_code' does not follow canonical 'NNNN AA' format (value redacted).",
            "Normalized Dutch postal code format to 'NNNN AA' (value redacted).",
            relations));

    private static void CheckDuplicateLocations(
        List<Location> locations,
        Dictionary<int, HashSet<int>> inventoryItemsByLocation,
        Dictionary<int, int> transfersFromLocation,
        Dictionary<int, int> transfersToLocation,
        List<DataIntegrityFinding> findings)
    {
        IEnumerable<IGrouping<LocationCodeKey, Location>> duplicateGroups = locations
            .Where(location => !string.IsNullOrWhiteSpace(location.Code))
            .GroupBy(location => new LocationCodeKey(location.WarehouseId, location.Code.Trim().ToUpperInvariant()))
            .Where(group => group.Count() > 1);

        foreach (IGrouping<LocationCodeKey, Location> group in duplicateGroups)
        {
            List<Location> ordered = group.OrderBy(location => location.Id).ToList();
            Location primary = ordered[0];
            HashSet<int> primaryItems = inventoryItemsByLocation.GetValueOrDefault(primary.Id) ?? [];

            for (int index = 1; index < ordered.Count; index++)
            {
                Location duplicate = ordered[index];
                HashSet<int> dupItems = inventoryItemsByLocation.GetValueOrDefault(duplicate.Id) ?? [];
                int overlap = dupItems.Count(primaryItems.Contains);

                findings.Add(new DataIntegrityFinding(
                    "DUP_LOCATION_CODE",
                    "Locations",
                    Key(duplicate.Id),
                    DataIntegrityCategory.Unrepairable,
                    DataIntegrityAction.FlaggedForArchiving,
                    $"Duplicate location code '{duplicate.Code}' in warehouse {duplicate.WarehouseId}; conflicts with location {primary.Id} (inventory item overlap: {overlap}).",
                    "Flagged for PO review / archiving (#85); record and relations preserved (cannot auto-merge or delete).",
                    $"inventory_rows={dupItems.Count}, transfers_from={transfersFromLocation.GetValueOrDefault(duplicate.Id)}, transfers_to={transfersToLocation.GetValueOrDefault(duplicate.Id)}, primary_inventory_rows={primaryItems.Count}"));
            }
        }
    }

    private static void CheckOrphanReferences(
        List<Location> locations,
        List<Inventory> inventories,
        List<Item> items,
        List<Order> orders,
        List<OrderItem> orderItems,
        List<Shipment> shipments,
        List<ShipmentItem> shipmentItems,
        List<Transfer> transfers,
        List<TransferItem> transferItems,
        HashSet<int> warehouseIds,
        HashSet<int> locationIds,
        HashSet<int> itemIds,
        HashSet<int> itemLineIds,
        HashSet<int> itemGroupIds,
        HashSet<int> itemTypeIds,
        HashSet<int> supplierIds,
        HashSet<int> clientIds,
        HashSet<int> orderIds,
        HashSet<int> shipmentIds,
        HashSet<int> transferIds,
        Dictionary<int, int> orderItemCounts,
        Dictionary<int, int> shipmentItemCounts,
        Dictionary<int, int> transferItemCounts,
        Dictionary<int, List<Shipment>> shipmentsByOrder,
        Dictionary<int, HashSet<int>> inventoryItemsByLocation,
        Dictionary<int, int> transfersFromLocation,
        Dictionary<int, int> transfersToLocation,
        Dictionary<int, int> inventoryRowsByItem,
        Dictionary<int, int> orderItemsByItem,
        Dictionary<int, int> shipmentItemsByItem,
        Dictionary<int, int> transferItemsByItem,
        List<DataIntegrityFinding> findings)
    {
        foreach (Location location in locations)
        {
            if (!warehouseIds.Contains(location.WarehouseId))
            {
                string relations = FormatLocationRelations(location.Id, inventoryItemsByLocation, transfersFromLocation, transfersToLocation);
                FlagOrphan("Locations", Key(location.Id), "warehouse_id", location.WarehouseId, "Warehouses", relations, findings);
            }
        }

        foreach (Inventory inventory in inventories)
        {
            string key = $"{inventory.ItemId}:{inventory.LocationId}";
            if (!itemIds.Contains(inventory.ItemId))
            {
                FlagOrphan("Inventories", key, "item_id", inventory.ItemId, "Items", null, findings);
            }

            if (!locationIds.Contains(inventory.LocationId))
            {
                FlagOrphan("Inventories", key, "location_id", inventory.LocationId, "Locations", null, findings);
            }
        }

        foreach (Item item in items)
        {
            string relations = FormatItemRelations(item.Id, inventoryRowsByItem, orderItemsByItem, shipmentItemsByItem, transferItemsByItem);
            if (!itemLineIds.Contains(item.ItemLineId))
            {
                FlagOrphan("Items", Key(item.Id), "item_line_id", item.ItemLineId, "ItemLines", relations, findings);
            }

            if (!itemGroupIds.Contains(item.ItemGroupId))
            {
                FlagOrphan("Items", Key(item.Id), "item_group_id", item.ItemGroupId, "ItemGroups", relations, findings);
            }

            if (!itemTypeIds.Contains(item.ItemTypeId))
            {
                FlagOrphan("Items", Key(item.Id), "item_type_id", item.ItemTypeId, "ItemTypes", relations, findings);
            }

            if (!supplierIds.Contains(item.SupplierId))
            {
                FlagOrphan("Items", Key(item.Id), "supplier_id", item.SupplierId, "Suppliers", relations, findings);
            }
        }

        foreach (Order order in orders)
        {
            string relations = FormatOrderRelations(order.Id, orderItemCounts, shipmentsByOrder);
            if (!clientIds.Contains(order.ClientId))
            {
                FlagOrphan("Orders", Key(order.Id), "client_id", order.ClientId, "Clients", relations, findings);
            }

            if (!clientIds.Contains(order.ShipToClientId))
            {
                FlagOrphan("Orders", Key(order.Id), "ship_to_client_id", order.ShipToClientId, "Clients", relations, findings);
            }

            if (!clientIds.Contains(order.BillToClientId))
            {
                FlagOrphan("Orders", Key(order.Id), "bill_to_client_id", order.BillToClientId, "Clients", relations, findings);
            }

            if (!warehouseIds.Contains(order.WarehouseId))
            {
                FlagOrphan("Orders", Key(order.Id), "warehouse_id", order.WarehouseId, "Warehouses", relations, findings);
            }
        }

        foreach (OrderItem item in orderItems)
        {
            if (!orderIds.Contains(item.OrderId))
            {
                FlagOrphan("OrderItems", Key(item.Id), "order_id", item.OrderId, "Orders", null, findings);
            }

            if (!itemIds.Contains(item.ItemId))
            {
                FlagOrphan("OrderItems", Key(item.Id), "item_id", item.ItemId, "Items", $"order_id={item.OrderId}", findings);
            }
        }

        foreach (Shipment shipment in shipments)
        {
            string relations = $"shipment_items={shipmentItemCounts.GetValueOrDefault(shipment.Id)}";
            if (shipment.OrderId.HasValue && !orderIds.Contains(shipment.OrderId.Value))
            {
                FlagOrphan("Shipments", Key(shipment.Id), "order_id", shipment.OrderId.Value, "Orders", relations, findings);
            }
        }

        foreach (ShipmentItem item in shipmentItems)
        {
            if (!shipmentIds.Contains(item.ShipmentId))
            {
                FlagOrphan("ShipmentItems", Key(item.Id), "shipment_id", item.ShipmentId, "Shipments", null, findings);
            }

            if (!itemIds.Contains(item.ItemId))
            {
                FlagOrphan("ShipmentItems", Key(item.Id), "item_id", item.ItemId, "Items", $"shipment_id={item.ShipmentId}", findings);
            }
        }

        foreach (Transfer transfer in transfers)
        {
            string relations = $"transfer_items={transferItemCounts.GetValueOrDefault(transfer.Id)}";
            if (!locationIds.Contains(transfer.FromLocationId))
            {
                FlagOrphan("Transfers", Key(transfer.Id), "from_location_id", transfer.FromLocationId, "Locations", relations, findings);
            }

            if (!locationIds.Contains(transfer.ToLocationId))
            {
                FlagOrphan("Transfers", Key(transfer.Id), "to_location_id", transfer.ToLocationId, "Locations", relations, findings);
            }
        }

        foreach (TransferItem item in transferItems)
        {
            if (!transferIds.Contains(item.TransferId))
            {
                FlagOrphan("TransferItems", Key(item.Id), "transfer_id", item.TransferId, "Transfers", null, findings);
            }

            if (!itemIds.Contains(item.ItemId))
            {
                FlagOrphan("TransferItems", Key(item.Id), "item_id", item.ItemId, "Items", $"transfer_id={item.TransferId}", findings);
            }
        }
    }

    private static void CheckNumericRanges(
        List<Inventory> inventories,
        List<Item> items,
        List<OrderItem> orderItems,
        List<ShipmentItem> shipmentItems,
        List<TransferItem> transferItems,
        List<DataIntegrityFinding> findings)
    {
        foreach (Inventory inv in inventories)
        {
            string key = $"{inv.ItemId}:{inv.LocationId}";
            if (inv.QuantityOnHand < 0) FlagNegative("Inventories", key, "quantity_on_hand", findings);
            if (inv.QuantityExpected < 0) FlagNegative("Inventories", key, "quantity_expected", findings);
            if (inv.QuantityOrdered < 0) FlagNegative("Inventories", key, "quantity_ordered", findings);
            if (inv.QuantityAllocated < 0) FlagNegative("Inventories", key, "quantity_allocated", findings);
        }

        foreach (Item item in items)
        {
            string key = Key(item.Id);
            if (item.CommodityCode < 0) FlagNegative("Items", key, "commodity_code", findings);
            if (item.UnitWeight < 0m) FlagNegative("Items", key, "unit_weight", findings);
            if (item.MinPurchaseQty < 0) FlagNegative("Items", key, "min_purchase_qty", findings);
            if (item.CaseSize < 0) FlagNegative("Items", key, "case_size", findings);
            if (item.OrderMultiple < 0) FlagNegative("Items", key, "order_multiple", findings);
        }

        foreach (OrderItem item in orderItems)
        {
            string key = Key(item.Id);
            string relations = $"order_id={item.OrderId}, item_id={item.ItemId}";
            if (item.Amount <= 0) FlagInvalidAmount("OrderItems", key, relations, findings);
            if (item.UnitPrice < 0m) FlagNegative("OrderItems", key, "unit_price", findings, relations);
        }

        foreach (ShipmentItem item in shipmentItems)
        {
            if (item.Amount <= 0)
            {
                FlagInvalidAmount("ShipmentItems", Key(item.Id), $"shipment_id={item.ShipmentId}, item_id={item.ItemId}", findings);
            }
        }

        foreach (TransferItem item in transferItems)
        {
            if (item.Amount <= 0)
            {
                FlagInvalidAmount("TransferItems", Key(item.Id), $"transfer_id={item.TransferId}, item_id={item.ItemId}", findings);
            }
        }
    }

    private static void CheckOrderDates(
        List<Order> orders,
        Dictionary<int, int> orderItemCounts,
        Dictionary<int, List<Shipment>> shipmentsByOrder,
        List<DataIntegrityFinding> findings)
    {
        foreach (Order order in orders)
        {
            string relations = FormatOrderRelations(order.Id, orderItemCounts, shipmentsByOrder);
            if (order.OrderDate == default || order.RequestDate == default)
            {
                findings.Add(new DataIntegrityFinding(
                    "INVALID_DATE_RANGE",
                    "Orders",
                    Key(order.Id),
                    DataIntegrityCategory.Unrepairable,
                    DataIntegrityAction.FlaggedForArchiving,
                    "Order is missing order_date or request_date.",
                    "Flagged for PO review / archiving (#85); record and relations preserved.",
                    relations));
            }
            else if (order.RequestDate < order.OrderDate)
            {
                findings.Add(new DataIntegrityFinding(
                    "INVALID_DATE_RANGE",
                    "Orders",
                    Key(order.Id),
                    DataIntegrityCategory.Unrepairable,
                    DataIntegrityAction.FlaggedForArchiving,
                    "Order request_date is before order_date.",
                    "Flagged for PO review / archiving (#85); record and relations preserved.",
                    relations));
            }
        }
    }

    private static void CheckShipmentDates(
        List<Shipment> shipments,
        Dictionary<int, int> shipmentItemCounts,
        List<DataIntegrityFinding> findings)
    {
        foreach (Shipment shipment in shipments)
        {
            if (shipment.ShipmentDate == default)
            {
                findings.Add(new DataIntegrityFinding(
                    "INVALID_DATE_RANGE",
                    "Shipments",
                    Key(shipment.Id),
                    DataIntegrityCategory.Unrepairable,
                    DataIntegrityAction.FlaggedForArchiving,
                    "Shipment is missing shipment_date.",
                    "Flagged for PO review / archiving (#85); record and relations preserved.",
                    $"shipment_items={shipmentItemCounts.GetValueOrDefault(shipment.Id)}"));
            }
        }
    }

    private static void CheckSelfTransfers(
        List<Transfer> transfers,
        Dictionary<int, int> transferItemCounts,
        List<DataIntegrityFinding> findings)
    {
        foreach (Transfer transfer in transfers)
        {
            if (transfer.FromLocationId == transfer.ToLocationId)
            {
                findings.Add(new DataIntegrityFinding(
                    "SELF_TRANSFER",
                    "Transfers",
                    Key(transfer.Id),
                    DataIntegrityCategory.Unrepairable,
                    DataIntegrityAction.FlaggedForArchiving,
                    $"Transfer has identical from_location_id and to_location_id ({transfer.FromLocationId}).",
                    "Flagged for PO review / archiving (#85); record and relations preserved.",
                    $"transfer_items={transferItemCounts.GetValueOrDefault(transfer.Id)}"));
            }
        }
    }

    private static void CheckRequiredFieldsAndEmails(
        List<Client> clients,
        List<Supplier> suppliers,
        List<Warehouse> warehouses,
        List<Location> locations,
        List<Item> items,
        List<ItemLine> itemLines,
        List<ItemGroup> itemGroups,
        List<ItemType> itemTypes,
        List<Order> orders,
        List<Shipment> shipments,
        List<Transfer> transfers,
        Dictionary<int, int> ordersByClient,
        Dictionary<int, int> ordersByWarehouse,
        Dictionary<int, int> itemsBySupplier,
        Dictionary<int, int> locationsByWarehouse,
        Dictionary<int, HashSet<int>> inventoryItemsByLocation,
        Dictionary<int, int> transfersFromLocation,
        Dictionary<int, int> transfersToLocation,
        Dictionary<int, int> inventoryRowsByItem,
        Dictionary<int, int> orderItemsByItem,
        Dictionary<int, int> shipmentItemsByItem,
        Dictionary<int, int> transferItemsByItem,
        Dictionary<int, int> orderItemCounts,
        Dictionary<int, List<Shipment>> shipmentsByOrder,
        Dictionary<int, int> shipmentItemCounts,
        Dictionary<int, int> transferItemCounts,
        List<DataIntegrityFinding> findings)
    {
        foreach (Client client in clients)
        {
            string key = Key(client.Id);
            string relations = $"orders={ordersByClient.GetValueOrDefault(client.Id)}";
            CheckRequired("Clients", key, "name", client.Name, relations, findings);
            CheckRequired("Clients", key, "address", client.Address, relations, findings);
            CheckRequired("Clients", key, "city", client.City, relations, findings);
            CheckRequired("Clients", key, "zip_code", client.ZipCode, relations, findings);
            CheckRequired("Clients", key, "province", client.Province, relations, findings);
            CheckRequired("Clients", key, "country", client.Country, relations, findings);
            CheckRequired("Clients", key, "contact_name", client.ContactName, relations, findings);
            CheckRequired("Clients", key, "contact_phone", client.ContactPhone, relations, findings);
            CheckRequired("Clients", key, "contact_email", client.ContactEmail, relations, findings);
            CheckEmail("Clients", key, "contact_email", client.ContactEmail, relations, findings);
        }

        foreach (Supplier supplier in suppliers)
        {
            string key = Key(supplier.Id);
            string relations = $"items={itemsBySupplier.GetValueOrDefault(supplier.Id)}";
            CheckRequired("Suppliers", key, "code", supplier.Code, relations, findings);
            CheckRequired("Suppliers", key, "name", supplier.Name, relations, findings);
            CheckRequired("Suppliers", key, "address", supplier.Address, relations, findings);
            CheckRequired("Suppliers", key, "city", supplier.City, relations, findings);
            CheckRequired("Suppliers", key, "zip_code", supplier.ZipCode, relations, findings);
            CheckRequired("Suppliers", key, "province", supplier.Province, relations, findings);
            CheckRequired("Suppliers", key, "country", supplier.Country, relations, findings);
            CheckRequired("Suppliers", key, "contact_name", supplier.ContactName, relations, findings);
            CheckRequired("Suppliers", key, "phone_number", supplier.PhoneNumber, relations, findings);
            CheckRequired("Suppliers", key, "reference", supplier.Reference, relations, findings);
        }

        foreach (Warehouse warehouse in warehouses)
        {
            string key = Key(warehouse.Id);
            string relations = $"locations={locationsByWarehouse.GetValueOrDefault(warehouse.Id)}, orders={ordersByWarehouse.GetValueOrDefault(warehouse.Id)}";
            CheckRequired("Warehouses", key, "code", warehouse.Code, relations, findings);
            CheckRequired("Warehouses", key, "name", warehouse.Name, relations, findings);
            CheckRequired("Warehouses", key, "address", warehouse.Address, relations, findings);
            CheckRequired("Warehouses", key, "city", warehouse.City, relations, findings);
            CheckRequired("Warehouses", key, "zip_code", warehouse.ZipCode, relations, findings);
            CheckRequired("Warehouses", key, "province", warehouse.Province, relations, findings);
            CheckRequired("Warehouses", key, "country", warehouse.Country, relations, findings);
            CheckRequired("Warehouses", key, "contact_name", warehouse.ContactName, relations, findings);
            CheckRequired("Warehouses", key, "contact_phone", warehouse.ContactPhone, relations, findings);
            CheckRequired("Warehouses", key, "contact_email", warehouse.ContactEmail, relations, findings);
            CheckEmail("Warehouses", key, "contact_email", warehouse.ContactEmail, relations, findings);
        }

        foreach (Location location in locations)
        {
            string key = Key(location.Id);
            string relations = FormatLocationRelations(location.Id, inventoryItemsByLocation, transfersFromLocation, transfersToLocation);
            CheckRequired("Locations", key, "code", location.Code, relations, findings);
            CheckRequired("Locations", key, "name", location.Name, relations, findings);
        }

        foreach (Item item in items)
        {
            string key = Key(item.Id);
            string relations = FormatItemRelations(item.Id, inventoryRowsByItem, orderItemsByItem, shipmentItemsByItem, transferItemsByItem);
            CheckRequired("Items", key, "code", item.Code, relations, findings);
            CheckRequired("Items", key, "description", item.Description, relations, findings);
        }

        foreach (ItemLine itemLine in itemLines)
        {
            CheckRequired("ItemLines", Key(itemLine.Id), "name", itemLine.Name, null, findings);
        }

        foreach (ItemGroup itemGroup in itemGroups)
        {
            CheckRequired("ItemGroups", Key(itemGroup.Id), "name", itemGroup.Name, null, findings);
        }

        foreach (ItemType itemType in itemTypes)
        {
            string key = Key(itemType.Id);
            CheckRequired("ItemTypes", key, "name", itemType.Name, null, findings);
            CheckRequired("ItemTypes", key, "description", itemType.Description, null, findings);
        }

        foreach (Order order in orders)
        {
            string key = Key(order.Id);
            string relations = FormatOrderRelations(order.Id, orderItemCounts, shipmentsByOrder);
            CheckRequired("Orders", key, "reference", order.Reference, relations, findings);
            CheckRequired("Orders", key, "customer_po_number", order.CustomerPoNumber, relations, findings);
            CheckRequired("Orders", key, "order_status", order.OrderStatus, relations, findings);
        }

        foreach (Shipment shipment in shipments)
        {
            string key = Key(shipment.Id);
            string relations = $"shipment_items={shipmentItemCounts.GetValueOrDefault(shipment.Id)}";
            CheckRequired("Shipments", key, "reference", shipment.Reference, relations, findings);
            CheckRequired("Shipments", key, "shipment_type", shipment.ShipmentType, relations, findings);
            CheckRequired("Shipments", key, "shipment_status", shipment.ShipmentStatus, relations, findings);
            CheckRequired("Shipments", key, "carrier_name", shipment.CarrierName, relations, findings);
            CheckRequired("Shipments", key, "shipping_method", shipment.ShippingMethod, relations, findings);
            CheckRequired("Shipments", key, "payment_type", shipment.PaymentType, relations, findings);
        }

        foreach (Transfer transfer in transfers)
        {
            CheckRequired("Transfers", Key(transfer.Id), "reference", transfer.Reference, $"transfer_items={transferItemCounts.GetValueOrDefault(transfer.Id)}", findings);
        }
    }

    private static void CheckDuplicateSupplierReferences(
        List<Supplier> suppliers,
        Dictionary<int, int> itemsBySupplier,
        List<DataIntegrityFinding> findings)
    {
        IEnumerable<IGrouping<string, Supplier>> duplicateGroups = suppliers
            .Where(supplier => !string.IsNullOrWhiteSpace(supplier.Reference))
            .GroupBy(supplier => supplier.Reference.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1);

        foreach (IGrouping<string, Supplier> group in duplicateGroups)
        {
            List<Supplier> ordered = group.OrderBy(supplier => supplier.Id).ToList();
            Supplier primary = ordered[0];
            for (int index = 1; index < ordered.Count; index++)
            {
                Supplier duplicate = ordered[index];
                findings.Add(new DataIntegrityFinding(
                    "DUP_SUPPLIER_REFERENCE",
                    "Suppliers",
                    Key(duplicate.Id),
                    DataIntegrityCategory.Warning,
                    DataIntegrityAction.Detected,
                    $"Duplicate supplier reference '{duplicate.Reference}' (shared with supplier {primary.Id}).",
                    "No automatic change; confirm with PO whether shared reference is intentional.",
                    $"items={itemsBySupplier.GetValueOrDefault(duplicate.Id)}"));
            }
        }
    }

    private static void CheckDuplicateCustomerPoNumbers(
        List<Order> orders,
        Dictionary<int, int> orderItemCounts,
        Dictionary<int, List<Shipment>> shipmentsByOrder,
        List<DataIntegrityFinding> findings)
    {
        IEnumerable<IGrouping<string, Order>> duplicateGroups = orders
            .Where(order => !string.IsNullOrWhiteSpace(order.CustomerPoNumber))
            .GroupBy(order => order.CustomerPoNumber.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1);

        foreach (IGrouping<string, Order> group in duplicateGroups)
        {
            List<Order> ordered = group.OrderBy(order => order.Id).ToList();
            Order primary = ordered[0];
            for (int index = 1; index < ordered.Count; index++)
            {
                Order duplicate = ordered[index];
                bool sameClient = duplicate.ClientId == primary.ClientId;
                findings.Add(new DataIntegrityFinding(
                    "DUP_CUSTOMER_PO_NUMBER",
                    "Orders",
                    Key(duplicate.Id),
                    DataIntegrityCategory.Warning,
                    DataIntegrityAction.Detected,
                    $"Duplicate customer_po_number '{duplicate.CustomerPoNumber}' (shared with order {primary.Id}, same_client={sameClient}).",
                    "No automatic change; confirm with PO whether customer PO numbers must be unique.",
                    FormatOrderRelations(duplicate.Id, orderItemCounts, shipmentsByOrder)));
            }
        }
    }

    private static void CheckItemLogisticsConsistency(List<Item> items, List<DataIntegrityFinding> findings)
    {
        foreach (Item item in items)
        {
            string key = Key(item.Id);
            if (string.Equals(item.PackagingType, "None", StringComparison.OrdinalIgnoreCase) && item.CaseSize > 1)
            {
                findings.Add(new DataIntegrityFinding(
                    "ITEM_PACKAGING_MISMATCH",
                    "Items",
                    key,
                    DataIntegrityCategory.Warning,
                    DataIntegrityAction.Detected,
                    $"Item has packaging_type 'None' with case_size {item.CaseSize}.",
                    "No automatic change; requires PO / catalog owner confirmation."));
            }

            if (item.CaseSize > 0 && item.MinPurchaseQty % item.CaseSize != 0)
            {
                findings.Add(new DataIntegrityFinding(
                    "ITEM_MIN_QTY_CASE_SIZE",
                    "Items",
                    key,
                    DataIntegrityCategory.Warning,
                    DataIntegrityAction.Detected,
                    $"Item min_purchase_qty ({item.MinPurchaseQty}) is not a multiple of case_size ({item.CaseSize}).",
                    "No automatic change; requires PO confirmation before altering purchasing terms."));
            }

            if (item.OrderMultiple > 0 && item.MinPurchaseQty % item.OrderMultiple != 0)
            {
                findings.Add(new DataIntegrityFinding(
                    "ITEM_MIN_QTY_ORDER_MULTIPLE",
                    "Items",
                    key,
                    DataIntegrityCategory.Warning,
                    DataIntegrityAction.Detected,
                    $"Item min_purchase_qty ({item.MinPurchaseQty}) is not a multiple of order_multiple ({item.OrderMultiple}).",
                    "No automatic change; requires PO confirmation before altering purchasing terms."));
            }

            if (item.CaseSize > 0 && item.OrderMultiple % item.CaseSize != 0)
            {
                findings.Add(new DataIntegrityFinding(
                    "ITEM_ORDER_MULTIPLE_CASE_SIZE",
                    "Items",
                    key,
                    DataIntegrityCategory.Warning,
                    DataIntegrityAction.Detected,
                    $"Item order_multiple ({item.OrderMultiple}) is not a multiple of case_size ({item.CaseSize}).",
                    "No automatic change; requires PO confirmation before altering purchasing terms."));
            }
        }
    }

    private static void CheckOrderShipmentConsistency(
        List<Order> orders,
        Dictionary<int, List<Shipment>> shipmentsByOrder,
        List<DataIntegrityFinding> findings)
    {
        foreach (Order order in orders)
        {
            List<Shipment> orderShipments = shipmentsByOrder.GetValueOrDefault(order.Id) ?? [];
            bool hasOutgoing = orderShipments.Any(shipment =>
                string.Equals(shipment.ShipmentType, "Outgoing", StringComparison.OrdinalIgnoreCase));

            if (string.Equals(order.OrderStatus, "Shipped", StringComparison.OrdinalIgnoreCase) && !hasOutgoing)
            {
                findings.Add(new DataIntegrityFinding(
                    "ORDER_SHIPPED_WITHOUT_OUTGOING",
                    "Orders",
                    Key(order.Id),
                    DataIntegrityCategory.Warning,
                    DataIntegrityAction.Detected,
                    "Order status is 'Shipped' without any 'Outgoing' shipment.",
                    "No automatic change; status rules require PO confirmation.",
                    $"shipments={orderShipments.Count}"));
            }

            if (string.Equals(order.OrderStatus, "Pending", StringComparison.OrdinalIgnoreCase))
            {
                int deliveredOutgoing = orderShipments.Count(shipment =>
                    string.Equals(shipment.ShipmentType, "Outgoing", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(shipment.ShipmentStatus, "Delivered", StringComparison.OrdinalIgnoreCase));
                if (deliveredOutgoing > 0)
                {
                    findings.Add(new DataIntegrityFinding(
                        "ORDER_PENDING_WITH_OUTGOING_DELIVERED",
                        "Orders",
                        Key(order.Id),
                        DataIntegrityCategory.Warning,
                        DataIntegrityAction.Detected,
                        $"Order status is 'Pending' while {deliveredOutgoing} outgoing shipment(s) are 'Delivered'.",
                        "No automatic change; status rules require PO confirmation.",
                        $"shipments={orderShipments.Count}, outgoing_delivered={deliveredOutgoing}"));
                }

                int transitOutgoing = orderShipments.Count(shipment =>
                    string.Equals(shipment.ShipmentType, "Outgoing", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(shipment.ShipmentStatus, "Transit", StringComparison.OrdinalIgnoreCase));
                if (transitOutgoing > 0)
                {
                    findings.Add(new DataIntegrityFinding(
                        "ORDER_PENDING_WITH_OUTGOING_TRANSIT",
                        "Orders",
                        Key(order.Id),
                        DataIntegrityCategory.Warning,
                        DataIntegrityAction.Detected,
                        $"Order status is 'Pending' while {transitOutgoing} outgoing shipment(s) are in 'Transit'.",
                        "No automatic change; status rules require PO confirmation.",
                        $"shipments={orderShipments.Count}, outgoing_transit={transitOutgoing}"));
                }
            }
        }
    }

    private static void FlagOrphan(
        string entity,
        string recordKey,
        string field,
        int targetId,
        string targetEntity,
        string? relations,
        List<DataIntegrityFinding> findings) =>
        findings.Add(new DataIntegrityFinding(
            "ORPHAN_REFERENCE",
            entity,
            recordKey,
            DataIntegrityCategory.Unrepairable,
            DataIntegrityAction.FlaggedForArchiving,
            $"Field '{field}' references missing {targetEntity} record {targetId}.",
            "Flagged for PO review / archiving (#85); record preserved.",
            relations));

    private static void FlagNegative(
        string entity,
        string recordKey,
        string field,
        List<DataIntegrityFinding> findings,
        string? relations = null) =>
        findings.Add(new DataIntegrityFinding(
            "NEGATIVE_QUANTITY",
            entity,
            recordKey,
            DataIntegrityCategory.Unrepairable,
            DataIntegrityAction.FlaggedForArchiving,
            $"Field '{field}' has a negative value.",
            "Flagged for PO review / archiving (#85); record preserved.",
            relations));

    private static void FlagInvalidAmount(
        string entity,
        string recordKey,
        string relations,
        List<DataIntegrityFinding> findings) =>
        findings.Add(new DataIntegrityFinding(
            "INVALID_AMOUNT",
            entity,
            recordKey,
            DataIntegrityCategory.Unrepairable,
            DataIntegrityAction.FlaggedForArchiving,
            "Field 'amount' must be greater than 0.",
            "Flagged for PO review / archiving (#85); record preserved.",
            relations));

    private static void CheckRequired(
        string entity,
        string recordKey,
        string field,
        string? value,
        string? relations,
        List<DataIntegrityFinding> findings)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            findings.Add(new DataIntegrityFinding(
                "EMPTY_REQUIRED_FIELD",
                entity,
                recordKey,
                DataIntegrityCategory.Unrepairable,
                DataIntegrityAction.FlaggedForArchiving,
                $"Required field '{field}' is empty or missing.",
                "Flagged for PO review / archiving (#85); record preserved.",
                relations));
        }
    }

    private static void CheckEmail(
        string entity,
        string recordKey,
        string field,
        string? value,
        string? relations,
        List<DataIntegrityFinding> findings)
    {
        if (!string.IsNullOrWhiteSpace(value) && !EmailValidator.IsValid(value))
        {
            findings.Add(new DataIntegrityFinding(
                "INVALID_EMAIL",
                entity,
                recordKey,
                DataIntegrityCategory.Unrepairable,
                DataIntegrityAction.FlaggedForArchiving,
                $"Field '{field}' does not contain a valid email address (value redacted).",
                "Flagged for PO review / archiving (#85); record preserved.",
                relations));
        }
    }

    private void LogFinding(DataIntegrityFinding finding)
    {
        if (logger is null)
        {
            return;
        }

        LogLevel level = finding.Action switch
        {
            DataIntegrityAction.FlaggedForArchiving => LogLevel.Error,
            DataIntegrityAction.Skipped => LogLevel.Warning,
            _ when finding.Category == DataIntegrityCategory.Warning => LogLevel.Warning,
            _ => LogLevel.Information,
        };

        logger.Log(
            level,
            "{RuleCode} {Entity} {RecordKey} [{Action}]: {Reason} | Outcome: {Outcome} | Relations: {Relations}",
            finding.RuleCode,
            finding.Entity,
            finding.RecordKey,
            finding.Action,
            finding.Reason,
            finding.Outcome,
            finding.PreservedRelations ?? "none");
    }

    private static bool PreScanEncryptedTable(
        CargoHubDbContext dbContext,
        string tableName,
        string[] encryptedColumns,
        List<DataIntegrityFinding> findings)
    {
        if (!dbContext.Database.IsRelational())
        {
            return false;
        }

        bool hasCorruptRow = false;
        DbConnection connection = dbContext.Database.GetDbConnection();
        bool openedHere = connection.State != ConnectionState.Open;
        if (openedHere)
        {
            connection.Open();
        }

        try
        {
            using DbCommand command = connection.CreateCommand();
            string columnList = string.Join(", ", encryptedColumns.Select(col => $"\"{col}\""));
            command.CommandText = $"SELECT \"id\", {columnList} FROM \"{tableName}\"";
            using DbDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                string key = Key(reader.GetInt32(0));
                for (int i = 0; i < encryptedColumns.Length; i++)
                {
                    int ordinal = i + 1;
                    string column = encryptedColumns[i];
                    if (reader.IsDBNull(ordinal))
                    {
                        hasCorruptRow = true;
                        findings.Add(new DataIntegrityFinding(
                            "UNEXPECTED_NULL",
                            tableName,
                            key,
                            DataIntegrityCategory.Unrepairable,
                            DataIntegrityAction.FlaggedForArchiving,
                            $"Required column '{column}' contains SQL NULL.",
                            "Flagged for PO review / archiving (#85); table materialization skipped to prevent crash."));
                        continue;
                    }

                    string stored = reader.GetString(ordinal);
                    if (PersonalDataCipher.IsEncrypted(stored))
                    {
                        try
                        {
                            _ = PersonalDataCipher.Decrypt(stored);
                        }
                        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException
                            or FormatException
                            or OverflowException
                            or ArgumentException)
                        {
                            hasCorruptRow = true;
                            findings.Add(new DataIntegrityFinding(
                                "CORRUPT_CIPHERTEXT",
                                tableName,
                                key,
                                DataIntegrityCategory.Unrepairable,
                                DataIntegrityAction.FlaggedForArchiving,
                                $"Encrypted column '{column}' could not be decrypted (value redacted).",
                                "Flagged for PO review / archiving (#85); table materialization skipped to prevent crash."));
                        }
                    }
                }
            }
        }
        finally
        {
            if (openedHere)
            {
                connection.Close();
            }
        }

        return hasCorruptRow;
    }

    private static HashSet<int> LoadIdsRaw(CargoHubDbContext dbContext, string tableName)
    {
        var ids = new HashSet<int>();
        DbConnection connection = dbContext.Database.GetDbConnection();
        bool openedHere = connection.State != ConnectionState.Open;
        if (openedHere)
        {
            connection.Open();
        }

        try
        {
            using DbCommand command = connection.CreateCommand();
            command.CommandText = $"SELECT \"id\" FROM \"{tableName}\"";
            using DbDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                ids.Add(reader.GetInt32(0));
            }
        }
        finally
        {
            if (openedHere)
            {
                connection.Close();
            }
        }

        return ids;
    }

    private static Dictionary<int, int> CountDistinctOrdersByClient(List<Order> orders)
    {
        var map = new Dictionary<int, HashSet<int>>();
        foreach (Order order in orders)
        {
            AddOrderRef(map, order.ClientId, order.Id);
            AddOrderRef(map, order.ShipToClientId, order.Id);
            AddOrderRef(map, order.BillToClientId, order.Id);
        }

        return map.ToDictionary(pair => pair.Key, pair => pair.Value.Count);

        static void AddOrderRef(Dictionary<int, HashSet<int>> target, int clientId, int orderId)
        {
            if (!target.TryGetValue(clientId, out HashSet<int>? set))
            {
                set = [];
                target[clientId] = set;
            }

            set.Add(orderId);
        }
    }

    private static string FormatLocationRelations(
        int locationId,
        Dictionary<int, HashSet<int>> inventoryItemsByLocation,
        Dictionary<int, int> transfersFromLocation,
        Dictionary<int, int> transfersToLocation) =>
        $"inventory_rows={inventoryItemsByLocation.GetValueOrDefault(locationId)?.Count ?? 0}, transfers_from={transfersFromLocation.GetValueOrDefault(locationId)}, transfers_to={transfersToLocation.GetValueOrDefault(locationId)}";

    private static string FormatItemRelations(
        int itemId,
        Dictionary<int, int> inventoryRowsByItem,
        Dictionary<int, int> orderItemsByItem,
        Dictionary<int, int> shipmentItemsByItem,
        Dictionary<int, int> transferItemsByItem) =>
        $"inventory_rows={inventoryRowsByItem.GetValueOrDefault(itemId)}, order_items={orderItemsByItem.GetValueOrDefault(itemId)}, shipment_items={shipmentItemsByItem.GetValueOrDefault(itemId)}, transfer_items={transferItemsByItem.GetValueOrDefault(itemId)}";

    private static Dictionary<int, int> CountBy<T>(IEnumerable<T> source, Func<T, int> keySelector) =>
        source.GroupBy(keySelector).ToDictionary(group => group.Key, group => group.Count());

    private static string FormatOrderRelations(
        int orderId,
        Dictionary<int, int> orderItemCounts,
        Dictionary<int, List<Shipment>> shipmentsByOrder) =>
        $"order_items={orderItemCounts.GetValueOrDefault(orderId)}, shipments={shipmentsByOrder.GetValueOrDefault(orderId)?.Count ?? 0}";

    private static string Key(int id) => id.ToString(CultureInfo.InvariantCulture);

    private readonly record struct LocationCodeKey(int WarehouseId, string CodeUpper);
}
