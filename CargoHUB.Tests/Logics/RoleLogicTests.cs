using CargoHUB.Access;
using CargoHUB.Logics;
using CargoHUB.Models;
using CargoHUB.Security;
using CargoHUB.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Logics;

[TestClass]
public sealed class RoleLogicTests : DatabaseTest
{
    private RoleLogic Logic => new(new RoleAccess(Context));

    protected override void SeedDatabase()
    {
        Context.Roles.Add(TestData.CreateRole(1, "picker", ("orders", "get"), ("orders", "put")));
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
    }

    [TestMethod]
    public void GetAllAndGetByIdReturnRolesWithTheirRights()
    {
        Assert.AreEqual(1, Logic.GetAll().Count);
        Role? role = Logic.GetById(1);
        Assert.AreEqual("picker", role?.Name);
        Assert.AreEqual(2, role?.Permissions.Count);
        Assert.IsNull(Logic.GetById(999));
        Assert.IsNull(Logic.GetById(0));
    }

    [TestMethod]
    public void AddStoresNameAndRightsLowercaseAndSetsTimestamps()
    {
        Role role = TestData.CreateRole(name: "  Shift_Lead ", rights: [("Orders", "GET"), ("inventories", " Put ")]);

        Role stored = Logic.Add(role);

        Assert.IsTrue(stored.Id > 0);
        Assert.AreEqual("shift_lead", stored.Name);
        CollectionAssert.AreEqual(
            new[] { "orders:get", "inventories:put" },
            stored.Permissions.Select(permission => $"{permission.Resource}:{permission.Method}").ToArray());
        Assert.IsTrue(stored.CreatedAt > TestData.CreatedAt);
        Assert.AreEqual(stored.CreatedAt, stored.UpdatedAt);
    }

    [TestMethod]
    public void AddAcceptsARoleWithoutRightsOrDescription()
    {
        Role role = TestData.CreateRole(name: "guest");
        role.Description = "  ";

        Role stored = Logic.Add(role);

        Assert.AreEqual(0, stored.Permissions.Count);
        Assert.IsNull(stored.Description);
    }

    [TestMethod]
    public void AddRejectsInvalidNames()
    {
        AssertInvalid(() => Logic.Add(TestData.CreateRole(name: " ")), "name is required.");
        AssertInvalid(
            () => Logic.Add(TestData.CreateRole(name: "shift lead")),
            "name may only contain letters, digits and '_' and must be 2 to 50 characters long.");
        AssertInvalid(
            () => Logic.Add(TestData.CreateRole(name: new string('a', 51))),
            "name may only contain letters, digits and '_' and must be 2 to 50 characters long.");
    }

    [TestMethod]
    public void AddRejectsRightsThatCanNeverMatchARequest()
    {
        AssertInvalid(
            () => Logic.Add(TestData.CreateRole(name: "guest", rights: [("orders", "get"), ("pallets", "get")])),
            "permissions[1].resource pallets is not a resource of the API.");
        // Item routes follow the rights of their parent resource.
        AssertInvalid(
            () => Logic.Add(TestData.CreateRole(name: "guest", rights: [("orderitems", "get")])),
            "permissions[0].resource orderitems is not a resource of the API.");
        AssertInvalid(
            () => Logic.Add(TestData.CreateRole(name: "guest", rights: [("orders", "patch")])),
            "permissions[0].method must be one of get, post, put or delete.");
        AssertInvalid(
            () => Logic.Add(TestData.CreateRole(name: "guest", rights: [("orders", "")])),
            "permissions[0].method is required.");
        AssertInvalid(
            () => Logic.Add(TestData.CreateRole(name: "guest", rights: [("orders", "get"), ("ORDERS", "GET")])),
            "get on orders appears more than once in permissions.");

        Role withNullRight = TestData.CreateRole(name: "guest");
        withNullRight.Permissions.Add(null!);
        AssertInvalid(() => Logic.Add(withNullRight), "permissions[0] is required.");

        Role withoutList = TestData.CreateRole(name: "guest");
        withoutList.Permissions = null!;
        AssertInvalid(() => Logic.Add(withoutList), "permissions is required.");
        Assert.AreEqual(1, Context.Roles.Count());
    }

    [TestMethod]
    public void AddAcceptsEveryResourceOfTheApi()
    {
        Role role = TestData.CreateRole(
            name: "everything",
            rights: ApiResources.Names.SelectMany(resource => ApiResources.Methods.Select(method => (resource, method))).ToArray());

        Assert.AreEqual(ApiResources.Names.Count * 4, Logic.Add(role).Permissions.Count);
    }

    [TestMethod]
    public void AddRejectsADuplicateNameRegardlessOfCase()
    {
        AssertConflict(() => Logic.Add(TestData.CreateRole(name: "PICKER")), "A role named picker already exists.");
    }

    [TestMethod]
    public void UpdateReplacesNameDescriptionAndRights()
    {
        Role update = TestData.CreateRole(name: "order_picker", rights: [("orders", "put"), ("transfers", "post")]);
        update.Description = "Picks orders";

        Role? stored = Logic.Update(1, update);

        Assert.IsNotNull(stored);
        Assert.AreEqual("order_picker", stored.Name);
        Assert.AreEqual("Picks orders", stored.Description);
        CollectionAssert.AreEquivalent(
            new[] { "orders:put", "transfers:post" },
            stored.Permissions.Select(permission => $"{permission.Resource}:{permission.Method}").ToArray());
        Assert.AreEqual(TestData.CreatedAt, stored.CreatedAt);
        Assert.IsTrue(stored.UpdatedAt > TestData.UpdatedAt);
        Assert.AreEqual(2, Context.Set<RolePermission>().Count());
    }

    [TestMethod]
    public void UpdateKeepsTheNameOfTheRoleItselfButRejectsAnotherRolesName()
    {
        Context.Roles.Add(TestData.CreateRole(2, "analyst"));
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        Assert.IsNotNull(Logic.Update(1, TestData.CreateRole(name: "picker")));
        AssertConflict(() => Logic.Update(1, TestData.CreateRole(name: "analyst")), "A role named analyst already exists.");
    }

    [TestMethod]
    public void UpdateOfAMissingRoleReturnsNull()
    {
        Assert.IsNull(Logic.Update(999, TestData.CreateRole(name: "guest")));
    }

    [TestMethod]
    public void RemoveDeletesTheRoleWithItsRights()
    {
        Logic.Remove(1);

        Assert.AreEqual(0, Context.Roles.Count());
        Assert.AreEqual(0, Context.Set<RolePermission>().Count());
    }

    [TestMethod]
    public void RemoveRejectsARoleThatIsStillAssigned()
    {
        Context.Users.Add(new User
        {
            Username = "j.jansen",
            DisplayName = "Jan Jansen",
            ApiKeyHash = ApiKeyHasher.Hash("personal-key"),
            Roles = [new UserRole { RoleId = 1 }],
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        AssertConflict(() => Logic.Remove(1), "Role 1 is still assigned to users.");
        Assert.AreEqual(1, Context.Roles.AsNoTracking().Count());
    }
}
