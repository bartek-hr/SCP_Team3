using CargoHUB.Access;
using CargoHUB.Datasource;
using CargoHUB.Models;
using CargoHUB.Security;
using CargoHUB.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Security;

[TestClass]
public sealed class AdminApiKeyTests : DatabaseTest
{
    private const string Key = "admin-key-0123456789-abcdefghijklmnop";
    private const string OtherKey = "other-admin-key-0123456789-abcdefghij";

    private ServiceProvider _services = null!;

    protected override void SeedDatabase()
    {
        Context.ApiKeys.Add(new ApiKey
        {
            App = "facility_management",
            KeyHash = ApiKeyHasher.Hash("legacy-facility-key-0123456789-abcdef"),
            Permissions = [new ApiKeyPermission { Resource = "clients", Method = "get" }],
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
    }

    [TestInitialize]
    public void CreateServices() =>
        _services = new ServiceCollection().AddSingleton<CargoHubDbContext>(Context).BuildServiceProvider();

    [TestCleanup]
    public void DisposeServices() => _services.Dispose();

    [DataTestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public async Task WithoutAKeyNoAdminAppExistsAsync(string? key)
    {
        await _services.SyncAdminApiKeyAsync(key);

        Assert.IsNull(FindAdminApp());
        Assert.AreEqual(1, Context.ApiKeys.Count());
    }

    [TestMethod]
    public async Task TheKeyIsStoredHashedWithOnlyUserAndRoleRightsAsync()
    {
        await _services.SyncAdminApiKeyAsync(Key);

        ApiKey stored = FindAdminApp()!;
        Assert.AreEqual(ApiKeyHasher.Hash(Key), stored.KeyHash);
        Assert.AreEqual(0, Context.ApiKeys.Count(apiKey => apiKey.KeyHash == Key), "The key is stored unhashed.");
        CollectionAssert.AreEquivalent(
            new[] { "users:get", "users:post", "users:put", "users:delete", "roles:get", "roles:post", "roles:put", "roles:delete" },
            stored.Permissions.Select(permission => $"{permission.Resource}:{permission.Method}").ToArray());

        Assert.IsTrue(ApiKeyAuthorization.HasAccess(stored, "/api/v2/users/1", "DELETE"));
        Assert.IsTrue(ApiKeyAuthorization.HasAccess(stored, "/api/v2/roles", "POST"));
        Assert.IsFalse(ApiKeyAuthorization.HasAccess(stored, "/api/v1/clients", "GET"));
        Assert.AreEqual(AdminApiKey.App, new ApiKeyAccess(Context).GetByHash(ApiKeyHasher.Hash(Key))?.App);
    }

    [TestMethod]
    public async Task ANewKeyReplacesTheOldOneAsync()
    {
        await _services.SyncAdminApiKeyAsync(Key);
        await _services.SyncAdminApiKeyAsync(OtherKey);

        var access = new ApiKeyAccess(Context);
        Assert.IsNull(access.GetByHash(ApiKeyHasher.Hash(Key)), "The old key still works.");
        Assert.AreEqual(AdminApiKey.App, access.GetByHash(ApiKeyHasher.Hash(OtherKey))?.App);
        Assert.AreEqual(1, Context.ApiKeys.Count(apiKey => apiKey.App == AdminApiKey.App));
    }

    [TestMethod]
    public async Task StartingAgainWithTheSameKeyChangesNothingAsync()
    {
        await _services.SyncAdminApiKeyAsync(Key);
        int[] permissionIds = FindAdminApp()!.Permissions.Select(permission => permission.Id).Order().ToArray();

        await _services.SyncAdminApiKeyAsync(Key);

        CollectionAssert.AreEqual(permissionIds, FindAdminApp()!.Permissions.Select(permission => permission.Id).Order().ToArray());
    }

    [TestMethod]
    public async Task TakingTheKeyOutOfTheEnvironmentRemovesTheAppAsync()
    {
        await _services.SyncAdminApiKeyAsync(Key);

        await _services.SyncAdminApiKeyAsync(null);

        Assert.IsNull(FindAdminApp());
        Assert.AreEqual(0, Context.Set<ApiKeyPermission>().Count(permission => permission.Resource == "users"));
        Assert.IsNull(new ApiKeyAccess(Context).GetByHash(ApiKeyHasher.Hash(Key)));
    }

    [TestMethod]
    public async Task AShortKeyIsRejectedAsync()
    {
        InvalidOperationException exception = await Assert.ThrowsExceptionAsync<InvalidOperationException>(
            () => _services.SyncAdminApiKeyAsync("too-short"));

        StringAssert.Contains(exception.Message, AdminApiKey.EnvironmentVariable);
        Assert.IsNull(FindAdminApp());
    }

    [TestMethod]
    public async Task AShortKeyPaddedWithWhitespaceIsRejectedAsync()
    {
        string padded = $"   {new string('a', AdminApiKey.MinimumLength - 1)}   ";

        InvalidOperationException exception = await Assert.ThrowsExceptionAsync<InvalidOperationException>(
            () => _services.SyncAdminApiKeyAsync(padded));

        StringAssert.Contains(exception.Message, AdminApiKey.EnvironmentVariable);
        Assert.IsNull(FindAdminApp());
    }

    [TestMethod]
    public async Task LeadingAndTrailingWhitespaceIsTrimmedBeforeHashingAsync()
    {
        await _services.SyncAdminApiKeyAsync($"  {Key}\n");

        ApiKey stored = FindAdminApp()!;
        Assert.AreEqual(ApiKeyHasher.Hash(Key), stored.KeyHash);
    }

    [TestMethod]
    public async Task TheKeyOfAnotherAppIsRejectedAsync()
    {
        await Assert.ThrowsExceptionAsync<InvalidOperationException>(
            () => _services.SyncAdminApiKeyAsync("legacy-facility-key-0123456789-abcdef"));

        Assert.IsNull(FindAdminApp());
    }

    private ApiKey? FindAdminApp()
    {
        Context.ChangeTracker.Clear();
        return Context.ApiKeys
            .AsNoTracking()
            .Include(apiKey => apiKey.Permissions)
            .SingleOrDefault(apiKey => apiKey.App == AdminApiKey.App);
    }
}
