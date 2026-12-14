using CargoHUB.Access;
using CargoHUB.Models;

namespace CargoHUB.Logics;

public sealed class ItemLogic(
    ItemAccess itemAccess,
    ItemLineAccess itemLineAccess,
    ItemGroupAccess itemGroupAccess,
    ItemTypeAccess itemTypeAccess,
    SupplierAccess supplierAccess)
{

    // Python: get_items()
    public IReadOnlyList<Item> GetAll() => itemAccess.GetAll();

    // Python: get_item(item_id)
    public Item? GetById(int id) => id > 0 ? itemAccess.GetById(id) : null;

    // Python: get_items_for_item_line(item_line_id) — returns item IDs, like Python did.
    public IReadOnlyList<int> GetIdsForItemLine(int itemLineId) => itemAccess.GetIdsForItemLine(itemLineId);

    // Python: get_items_for_item_group(item_group_id) — returns item IDs, like Python did.
    public IReadOnlyList<int> GetIdsForItemGroup(int itemGroupId) => itemAccess.GetIdsForItemGroup(itemGroupId);

    // Python: get_items_for_item_type(item_type_id) — returns item IDs, like Python did.
    public IReadOnlyList<int> GetIdsForItemType(int itemTypeId) => itemAccess.GetIdsForItemType(itemTypeId);

    // Python: get_items_for_supplier(supplier_id) — returns full items, like Python did.
    public IReadOnlyList<Item> GetForSupplier(int supplierId) => itemAccess.GetForSupplier(supplierId);

    // Python: add_item(item)
    public void Add(Item item)
    {
        Validate(item);
        Validation.NotNegative(item.Id, "id");

        if (item.Id > 0 && GetById(item.Id) is not null)
        {
            throw new InvalidOperationException($"An item with ID {item.Id} already exists.");
        }

        item.CreatedAt = DateTime.UtcNow;
        item.UpdatedAt = item.CreatedAt;
        itemAccess.Add(item);
    }

    // Python: update_item(item_id, item)
    public bool Update(int id, Item item)
    {
        if (id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        if (GetById(id) is null)
        {
            return false;
        }

        Validate(item);
        Validation.MatchesRoute(item.Id, id);
        item.UpdatedAt = DateTime.UtcNow;
        return itemAccess.Update(id, item);
    }

    // Python: remove_item(item_id)
    public bool Remove(int id)
    {
        if (id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }

        if (GetById(id) is null)
        {
            return false;
        }

        // New in C#: Python removed the item even when stock or orders still pointed to it.
        if (itemAccess.IsInUse(id))
        {
            throw new InvalidOperationException($"Item {id} is still used by inventory, orders, shipments or transfers.");
        }

        return itemAccess.Remove(id);
    }

    // New in C#: the Python version did no validation.
    private void Validate(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);

        Validation.Required(item.Code, "code");
        Validation.Required(item.Description, "description");
        Validation.NotNegative(item.CommodityCode, "commodity_code");
        Validation.NotNegative(item.UnitWeight, "unit_weight");
        Validation.NotNegative(item.MinPurchaseQty, "min_purchase_qty");
        Validation.NotNegative(item.CaseSize, "case_size");
        Validation.NotNegative(item.OrderMultiple, "order_multiple");
        Validation.Reference(item.ItemLineId, "item_line_id", id => itemLineAccess.GetById(id) is not null);
        Validation.Reference(item.ItemGroupId, "item_group_id", id => itemGroupAccess.GetById(id) is not null);
        Validation.Reference(item.ItemTypeId, "item_type_id", id => itemTypeAccess.GetById(id) is not null);
        Validation.Reference(item.SupplierId, "supplier_id", id => supplierAccess.GetById(id) is not null);
    }
}
