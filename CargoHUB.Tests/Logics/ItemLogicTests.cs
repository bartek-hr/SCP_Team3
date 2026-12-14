using CargoHUB.Access;
using CargoHUB.Logics;
using CargoHUB.Models;
using CargoHUB.Tests.Infrastructure;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Logics;

[TestClass]
public sealed class ItemLogicTests : DatabaseTest
{
    private ItemLogic Logic => new(
        new ItemAccess(Context),
        new ItemLineAccess(Context),
        new ItemGroupAccess(Context),
        new ItemTypeAccess(Context),
        new SupplierAccess(Context));

    protected override void SeedDatabase()
    {
        Context.ItemLines.AddRange(TestData.CreateItemLine(1), TestData.CreateItemLine(2));
        Context.ItemGroups.AddRange(TestData.CreateItemGroup(1), TestData.CreateItemGroup(2));
        Context.ItemTypes.AddRange(TestData.CreateItemType(1), TestData.CreateItemType(2));
        Context.Suppliers.AddRange(TestData.CreateSupplier(1), TestData.CreateSupplier(2));

        Item second = TestData.CreateCatalogItem(2, itemLineId: 2, itemGroupId: 1, code: "TST-ITEM-2");
        second.ItemTypeId = 2;
        second.SupplierId = 2;
        Context.Items.AddRange(
            TestData.CreateCatalogItem(1, itemLineId: 1, itemGroupId: 1),
            second,
            TestData.CreateCatalogItem(3, itemLineId: 1, itemGroupId: 2, code: "TST-ITEM-3"));
        Context.SaveChanges();
    }

    [TestMethod]
    public void GetAllAndGetByIdReturnStoredItems()
    {
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, Logic.GetAll().Select(item => item.Id).ToArray());
        Item? item = Logic.GetById(2);
        Assert.AreEqual("TST-ITEM-2", item?.Code);
        Assert.AreEqual("0012345678905", item?.Barcode);
        Assert.AreEqual(1.5m, item?.UnitWeight);
        Assert.IsNull(Logic.GetById(999));
        Assert.IsNull(Logic.GetById(0));
        Assert.IsNull(Logic.GetById(-1));
    }

    [TestMethod]
    public void RelationLookupsReturnMatchingItems()
    {
        CollectionAssert.AreEqual(new[] { 1, 3 }, Logic.GetIdsForItemLine(1).ToArray());
        CollectionAssert.AreEqual(new[] { 1, 2 }, Logic.GetIdsForItemGroup(1).ToArray());
        CollectionAssert.AreEqual(new[] { 1, 3 }, Logic.GetIdsForItemType(1).ToArray());
        CollectionAssert.AreEqual(new[] { 2 }, Logic.GetForSupplier(2).Select(item => item.Id).ToArray());

        Assert.AreEqual(0, Logic.GetIdsForItemLine(999).Count);
        Assert.AreEqual(0, Logic.GetIdsForItemGroup(999).Count);
        Assert.AreEqual(0, Logic.GetIdsForItemType(999).Count);
        Assert.AreEqual(0, Logic.GetForSupplier(999).Count);
    }

    [TestMethod]
    public void AddPersistsItemAndSetsTimestamps()
    {
        Item item = TestData.CreateCatalogItem(code: "NEW-ITEM");

        Logic.Add(item);

        Item? stored = Logic.GetById(item.Id);
        Assert.IsNotNull(stored);
        Assert.AreEqual("NEW-ITEM", stored.Code);
        Assert.IsTrue(stored.CreatedAt > TestData.UpdatedAt);
        Assert.AreEqual(stored.CreatedAt, stored.UpdatedAt);
    }

    [TestMethod]
    public void AddRejectsInvalidItems()
    {
        Item missingCode = TestData.CreateCatalogItem();
        missingCode.Code = " ";
        Item negativeWeight = TestData.CreateCatalogItem();
        negativeWeight.UnitWeight = -1;
        Item negativeQuantity = TestData.CreateCatalogItem();
        negativeQuantity.CaseSize = -1;

        Assert.ThrowsException<ArgumentNullException>(() => Logic.Add(null!));
        Assert.ThrowsException<ArgumentException>(() => Logic.Add(missingCode));
        Assert.ThrowsException<ArgumentException>(() => Logic.Add(negativeWeight));
        Assert.ThrowsException<ArgumentException>(() => Logic.Add(negativeQuantity));
        Assert.ThrowsException<ArgumentException>(() => Logic.Add(TestData.CreateCatalogItem(itemLineId: 999)));
        Assert.ThrowsException<ArgumentException>(() => Logic.Add(TestData.CreateCatalogItem(itemGroupId: 999)));
        Assert.AreEqual(3, Logic.GetAll().Count);
    }

    [TestMethod]
    public void AddRejectsDuplicateAndNegativeIds()
    {
        Assert.ThrowsException<InvalidOperationException>(() => Logic.Add(TestData.CreateCatalogItem(1)));
        AssertInvalid(() => Logic.Add(TestData.CreateCatalogItem(-1)), "id cannot be negative.");
        Assert.AreEqual(3, Logic.GetAll().Count);
    }

    [TestMethod]
    public void UpdateCopiesFieldsPreservesCreationTimeAndReturnsFalseForMissingItem()
    {
        Item updated = TestData.CreateCatalogItem(1, itemLineId: 2, itemGroupId: 2, code: "UPDATED");
        updated.UnitWeight = 9.25m;
        updated.CreatedAt = DateTime.UtcNow;

        Assert.IsTrue(Logic.Update(1, updated));
        Item? stored = Logic.GetById(1);
        Assert.AreEqual("UPDATED", stored?.Code);
        Assert.AreEqual(9.25m, stored?.UnitWeight);
        Assert.AreEqual(2, stored?.ItemLineId);
        Assert.AreEqual(2, stored?.ItemGroupId);
        Assert.AreEqual(TestData.CreatedAt, stored?.CreatedAt);
        Assert.IsTrue(stored?.UpdatedAt > TestData.UpdatedAt);
        Assert.ThrowsException<ArgumentException>(() => Logic.Update(1, TestData.CreateCatalogItem(itemLineId: 999)));
        Assert.IsFalse(Logic.Update(999, TestData.CreateCatalogItem()));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => Logic.Update(0, TestData.CreateCatalogItem()));
    }

    [TestMethod]
    public void RemoveDeletesItemAndReturnsFalseForMissingItem()
    {
        Assert.IsTrue(Logic.Remove(1));
        Assert.IsNull(Logic.GetById(1));
        Assert.IsFalse(Logic.Remove(1));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => Logic.Remove(0));
    }

    [TestMethod]
    public void InvalidInputNamesTheJsonField()
    {
        Item missingCode = TestData.CreateCatalogItem();
        missingCode.Code = " ";
        Item missingDescription = TestData.CreateCatalogItem();
        missingDescription.Description = string.Empty;
        Item negativeWeight = TestData.CreateCatalogItem();
        negativeWeight.UnitWeight = -0.1m;
        Item negativeCaseSize = TestData.CreateCatalogItem();
        negativeCaseSize.CaseSize = -1;
        Item negativeMinimum = TestData.CreateCatalogItem();
        negativeMinimum.MinPurchaseQty = -1;
        Item negativeMultiple = TestData.CreateCatalogItem();
        negativeMultiple.OrderMultiple = -1;
        Item unknownType = TestData.CreateCatalogItem();
        unknownType.ItemTypeId = 999;
        Item missingSupplier = TestData.CreateCatalogItem();
        missingSupplier.SupplierId = 0;

        AssertInvalid(() => Logic.Add(missingCode), "code is required.");
        AssertInvalid(() => Logic.Add(missingDescription), "description is required.");
        AssertInvalid(() => Logic.Add(negativeWeight), "unit_weight cannot be negative.");
        AssertInvalid(() => Logic.Add(negativeCaseSize), "case_size cannot be negative.");
        AssertInvalid(() => Logic.Add(negativeMinimum), "min_purchase_qty cannot be negative.");
        AssertInvalid(() => Logic.Add(negativeMultiple), "order_multiple cannot be negative.");
        AssertInvalid(() => Logic.Add(TestData.CreateCatalogItem(itemLineId: 999)), "item_line_id 999 does not exist.");
        AssertInvalid(() => Logic.Add(TestData.CreateCatalogItem(itemGroupId: 999)), "item_group_id 999 does not exist.");
        AssertInvalid(() => Logic.Add(unknownType), "item_type_id 999 does not exist.");
        AssertInvalid(() => Logic.Add(missingSupplier), "supplier_id 0 does not exist.");
        AssertInvalid(() => Logic.Update(1, unknownType), "item_type_id 999 does not exist.");
        AssertInvalid(() => Logic.Update(1, TestData.CreateCatalogItem(2)), "id 2 in the body does not match id 1 in the URL.");
        AssertConflict(() => Logic.Add(TestData.CreateCatalogItem(1)), "An item with ID 1 already exists.");
        Assert.AreEqual(3, Logic.GetAll().Count);
    }

    [TestMethod]
    public void RemoveRefusesItemThatIsStillUsed()
    {
        const string message = " is still used by inventory, orders, shipments or transfers.";
        Context.Inventories.Add(new Inventory { ItemId = 1, LocationId = 1 });
        Context.Orders.Add(TestData.CreateOrder(1, items: TestData.CreateOrderItem(2, 5)));
        Context.Shipments.Add(TestData.CreateShipment(1, items: TestData.CreateShipmentItem(3, 5)));
        Context.SaveChanges();

        AssertConflict(() => Logic.Remove(1), "Item 1" + message);
        AssertConflict(() => Logic.Remove(2), "Item 2" + message);
        AssertConflict(() => Logic.Remove(3), "Item 3" + message);
        Assert.AreEqual(3, Logic.GetAll().Count);
    }

    [TestMethod]
    public void GetExistingIdsReturnsOnlyStoredItems()
    {
        IReadOnlySet<int> existing = new ItemAccess(Context).GetExistingIds([1, 3, 3, 999, 0]);

        CollectionAssert.AreEquivalent(new[] { 1, 3 }, existing.ToArray());
    }
}
