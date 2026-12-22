using CargoHUB.Access;
using CargoHUB.Logics;
using CargoHUB.Models;
using CargoHUB.Security;
using CargoHUB.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Logics;

[TestClass]
public sealed class UserLogicTests : DatabaseTest
{
    private UserLogic Logic => new(new UserAccess(Context), new RoleAccess(Context));

    protected override void SeedDatabase()
    {
        Context.Roles.Add(TestData.CreateRole(1, "picker", ("orders", "get")));
        Context.Roles.Add(TestData.CreateRole(2, "analyst", ("orders", "get")));
        Context.Users.Add(TestData.CreateUser(1, "j.jansen", 1));
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
    }

    [TestMethod]
    public void GetAllAndGetByIdReturnUsersWithTheirRoles()
    {
        Assert.AreEqual(1, Logic.GetAll().Count);
        User? user = Logic.GetById(1);
        Assert.AreEqual("j.jansen", user?.Username);
        Assert.AreEqual("picker", user?.Roles.Single().Role?.Name);
        Assert.IsNull(Logic.GetById(999));
        Assert.IsNull(Logic.GetById(0));
    }

    [TestMethod]
    public void AddCreatesAPersonalKeyAndStoresOnlyItsHash()
    {
        (User user, string apiKey) = Logic.Add(TestData.CreateUser(username: "p.pieters", roleIds: [1, 2]));

        Assert.IsTrue(apiKey.Length >= AdminApiKey.MinimumLength, apiKey);
        User stored = Context.Users.AsNoTracking().Single(stored => stored.Id == user.Id);
        Assert.AreEqual(ApiKeyHasher.Hash(apiKey), stored.ApiKeyHash);
        Assert.AreEqual(0, Context.Users.Count(stored => stored.ApiKeyHash == apiKey), "The key is stored unhashed.");
        CollectionAssert.AreEqual(new[] { "picker", "analyst" }, user.Roles.Select(userRole => userRole.Role!.Name).ToArray());
        Assert.IsTrue(user.IsActive);
        Assert.AreEqual(user.CreatedAt, user.UpdatedAt);
    }

    [TestMethod]
    public void EveryUserGetsADifferentKey()
    {
        string first = Logic.Add(TestData.CreateUser(username: "first")).ApiKey;
        string second = Logic.Add(TestData.CreateUser(username: "second")).ApiKey;

        Assert.AreNotEqual(first, second);
    }

    [TestMethod]
    public void AddNormalizesTheInputAndAcceptsAUserWithoutEmailOrRoles()
    {
        User user = TestData.CreateUser(username: "  P.Pieters ");
        user.DisplayName = " Piet Pieters ";
        user.Email = "  ";

        User stored = Logic.Add(user).User;

        Assert.AreEqual("p.pieters", stored.Username);
        Assert.AreEqual("Piet Pieters", stored.DisplayName);
        Assert.IsNull(stored.Email);
        Assert.AreEqual(0, stored.Roles.Count);
    }

    [TestMethod]
    public void AddRejectsInvalidUsers()
    {
        const string usernameMessage = "username may only contain letters, digits, '.', '_' and '-' and must be 3 to 50 characters long.";
        AssertInvalid(() => Logic.Add(TestData.CreateUser(username: "")), "username is required.");
        AssertInvalid(() => Logic.Add(TestData.CreateUser(username: "jan jansen")), usernameMessage);
        AssertInvalid(() => Logic.Add(TestData.CreateUser(username: "jj")), usernameMessage);
        AssertInvalid(() => Logic.Add(TestData.CreateUser(username: "jan@example.com")), usernameMessage);

        User withoutName = TestData.CreateUser(username: "p.pieters");
        withoutName.DisplayName = " ";
        AssertInvalid(() => Logic.Add(withoutName), "display_name is required.");

        User longName = TestData.CreateUser(username: "p.pieters");
        longName.DisplayName = new string('a', 101);
        AssertInvalid(() => Logic.Add(longName), "display_name cannot be longer than 100 characters.");

        User badEmail = TestData.CreateUser(username: "p.pieters");
        badEmail.Email = "not an email";
        AssertInvalid(() => Logic.Add(badEmail), "email must be a valid email address.");

        Assert.AreEqual(1, Context.Users.Count());
    }

    [TestMethod]
    public void AddRejectsUnknownAndRepeatedRoles()
    {
        AssertInvalid(() => Logic.Add(TestData.CreateUser(username: "p.pieters", roleIds: [1, 99])), "role_ids[1] 99 does not exist.");
        AssertInvalid(() => Logic.Add(TestData.CreateUser(username: "p.pieters", roleIds: [1, 1])), "role 1 appears more than once in role_ids.");

        User withNullRole = TestData.CreateUser(username: "p.pieters");
        withNullRole.Roles.Add(null!);
        AssertInvalid(() => Logic.Add(withNullRole), "role_ids[0] is required.");

        User withoutList = TestData.CreateUser(username: "p.pieters");
        withoutList.Roles = null!;
        AssertInvalid(() => Logic.Add(withoutList), "role_ids is required.");
    }

    [TestMethod]
    public void AddRejectsAUsernameThatIsTakenRegardlessOfCase()
    {
        AssertConflict(() => Logic.Add(TestData.CreateUser(username: "J.Jansen")), "A user with username j.jansen already exists.");
    }

    [TestMethod]
    public void UpdateReplacesDetailsAndRolesButKeepsTheKey()
    {
        string keyHash = Context.Users.AsNoTracking().Single().ApiKeyHash;
        User update = TestData.CreateUser(username: "jan.jansen", roleIds: [2]);
        update.Email = null;

        User? stored = Logic.Update(1, update, isActive: null);

        Assert.IsNotNull(stored);
        Assert.AreEqual("jan.jansen", stored.Username);
        Assert.IsNull(stored.Email);
        Assert.AreEqual("analyst", stored.Roles.Single().Role?.Name);
        Assert.AreEqual(keyHash, stored.ApiKeyHash);
        Assert.AreEqual(TestData.CreatedAt, stored.CreatedAt);
        Assert.IsTrue(stored.UpdatedAt > TestData.UpdatedAt);
        Assert.AreEqual(1, Context.Users.AsNoTracking().Include(user => user.Roles).Single().Roles.Count);
    }

    [TestMethod]
    public void UpdateOnlyChangesTheActiveStateWhenItIsGiven()
    {
        Assert.IsFalse(Logic.Update(1, TestData.CreateUser(roleIds: [1]), isActive: false)!.IsActive);
        Assert.IsFalse(Logic.Update(1, TestData.CreateUser(roleIds: [1]), isActive: null)!.IsActive);
        Assert.IsTrue(Logic.Update(1, TestData.CreateUser(roleIds: [1]), isActive: true)!.IsActive);
    }

    [TestMethod]
    public void UpdateRejectsAnotherUsersNameAndReturnsNullForAMissingUser()
    {
        Logic.Add(TestData.CreateUser(username: "p.pieters"));

        AssertConflict(() => Logic.Update(1, TestData.CreateUser(username: "p.pieters"), isActive: null), "A user with username p.pieters already exists.");
        Assert.IsNull(Logic.Update(999, TestData.CreateUser(username: "someone"), isActive: null));
    }

    [TestMethod]
    public void RotateApiKeyReplacesTheHashSoTheOldKeyStopsWorking()
    {
        (User user, string oldKey) = Logic.Add(TestData.CreateUser(username: "p.pieters"));

        string? newKey = Logic.RotateApiKey(user.Id);

        Assert.IsNotNull(newKey);
        Assert.AreNotEqual(oldKey, newKey);
        string storedHash = Context.Users.AsNoTracking().Single(stored => stored.Id == user.Id).ApiKeyHash;
        Assert.AreEqual(ApiKeyHasher.Hash(newKey), storedHash);
        Assert.AreEqual(0, Context.Users.Count(stored => stored.ApiKeyHash == ApiKeyHasher.Hash(oldKey)));
        Assert.IsNull(Logic.RotateApiKey(999));
    }

    [TestMethod]
    public void RemoveDeletesTheUserButNotItsRoles()
    {
        Logic.Remove(1);

        Assert.AreEqual(0, Context.Users.Count());
        Assert.AreEqual(0, Context.Set<UserRole>().Count());
        Assert.AreEqual(2, Context.Roles.Count());
    }
}
