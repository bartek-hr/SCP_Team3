using System.Net;
using System.Text;
using System.Text.Json;
using CargoHUB.Access;
using CargoHUB.Datasource;
using CargoHUB.Framework;
using CargoHUB.Logics;
using CargoHUB.Models;
using CargoHUB.Security;
using CargoHUB.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Security;

// Sends real HTTP requests through the middleware and the V1 routes.
[TestClass]
public sealed class ApiKeyAuthorizationTests : DatabaseTest
{
    private const string ReaderKey = "test-reader-key";
    private const string ManagerKey = "test-manager-key";

    private WebApplication _app = null!;
    private HttpClient _client = null!;

    protected override void SeedDatabase()
    {
        Context.Clients.Add(TestData.CreateClient(1));
        Context.ApiKeys.Add(CreateApiKey("reader", ReaderKey, ("clients", "get"), ("orders", "get")));
        Context.ApiKeys.Add(CreateApiKey(
            "manager", ManagerKey, ("clients", "get"), ("clients", "post"), ("clients", "put"), ("clients", "delete")));
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
    }

    [TestInitialize]
    public async Task StartApplicationAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<CargoHubDbContext>(Context);
        builder.Services.AddScoped<ApiKeyAccess>();
        builder.Services.AddScoped<ClientAccess>();
        builder.Services.AddScoped<ClientLogic>();
        builder.Services.AddScoped<OrderItemDataAccess>();
        builder.Services.AddScoped<OrderDataAccess>();
        builder.Services.AddScoped<ItemAccess>();
        builder.Services.AddScoped<OrderItemLogic>();
        _app = builder.Build();
        _app.UseApiKeyAuthorization();
        _app.MapGet("/health/ready", () => "ready");
        _app.MapDiscoveredRoutes();
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    [TestCleanup]
    public async Task StopApplicationAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [TestMethod]
    public async Task RequestWithoutKeyGets401WithoutBodyAsync()
    {
        HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/api/v1/clients", key: null);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.AreEqual(string.Empty, await response.Content.ReadAsStringAsync());
    }

    [DataTestMethod]
    [DataRow("unknown-key")]
    [DataRow("TEST-READER-KEY")]
    [DataRow("")]
    public async Task RequestWithUnknownKeyGets401Async(string key)
    {
        HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/api/v1/clients", key);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task KeyWithRightGetsTheNormalResponseAsync()
    {
        HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/api/v1/clients/1", ReaderKey);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.AreEqual("Test Client", json.RootElement.GetProperty("name").GetString());
        Assert.AreEqual("test-client@example.com", json.RootElement.GetProperty("contact_email").GetString());
    }

    [DataTestMethod]
    [DataRow("POST", "/api/v1/clients")]
    [DataRow("PUT", "/api/v1/clients/1")]
    [DataRow("DELETE", "/api/v1/clients/1")]
    public async Task KeyWithoutRightForTheMethodGets403AndChangesNothingAsync(string method, string path)
    {
        Client mutated = TestData.CreateClient(1);
        mutated.Name = "Mutated Client";
        mutated.ContactEmail = "mutated@example.com";
        string body = JsonSerializer.Serialize(mutated);

        HttpResponseMessage response = await SendAsync(new HttpMethod(method), path, ReaderKey, body);

        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.AreEqual(string.Empty, await response.Content.ReadAsStringAsync());
        Assert.AreEqual(1, Context.Clients.Count());
        Client unchanged = Context.Clients.AsNoTracking().Single(client => client.Id == 1);
        Assert.AreEqual("Test Client", unchanged.Name);
        Assert.AreEqual("test-client@example.com", unchanged.ContactEmail);
    }

    [TestMethod]
    public async Task KeyWithRightForTheMethodMayChangeDataAsync()
    {
        HttpResponseMessage response = await SendAsync(HttpMethod.Delete, "/api/v1/clients/1", ManagerKey);

        Assert.IsTrue(response.IsSuccessStatusCode, $"Status was {(int)response.StatusCode}.");
        Assert.AreEqual(0, Context.Clients.Count());
    }

    [DataTestMethod]
    // The manager has no rights on warehouses at all.
    [DataRow("/api/v1/warehouses")]
    // A resource nobody has rights on, like the legacy API: 403 before the route is looked up.
    [DataRow("/api/v1/does_not_exist")]
    [DataRow("/api/v1")]
    public async Task KeyWithoutRightForTheResourceGets403Async(string path)
    {
        HttpResponseMessage response = await SendAsync(HttpMethod.Get, path, ManagerKey);

        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [TestMethod]
    public async Task ItemRoutesFollowTheRightsOfTheirParentResourceAsync()
    {
        // The reader may read orders, the manager may not.
        HttpResponseMessage allowed = await SendAsync(HttpMethod.Get, "/api/v1/orderitems/1", ReaderKey);
        HttpResponseMessage denied = await SendAsync(HttpMethod.Get, "/api/v1/orderitems/1", ManagerKey);

        // Past the key check: the route itself answers that order item 1 does not exist.
        Assert.AreEqual(HttpStatusCode.NotFound, allowed.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [TestMethod]
    public async Task RoutesOutsideTheApiStayOpenAsync()
    {
        HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/health/ready", key: null);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [TestMethod]
    public void OnlyTheHashOfAKeyIsStored()
    {
        ApiKey stored = Context.ApiKeys.AsNoTracking().Single(apiKey => apiKey.App == "reader");

        Assert.AreNotEqual(ReaderKey, stored.KeyHash);
        Assert.AreEqual(64, stored.KeyHash.Length);
        Assert.AreEqual(ApiKeyHasher.Hash(ReaderKey), stored.KeyHash);
    }

    // The migration must accept exactly the keys and rights of the legacy API.
    [TestMethod]
    public async Task MigrationSeedsTheLegacyAppsWithHashedKeysAsync()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using ServiceProvider services = new ServiceCollection()
            .AddDbContext<CargoHubDbContext>(options => options.UseSqlite(connection))
            .BuildServiceProvider();
        await services.ApplyMigrationsAsync();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        CargoHubDbContext context = scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();
        var access = new ApiKeyAccess(context);

        using JsonDocument users = JsonDocument.Parse(await File.ReadAllTextAsync(FindLegacyUserFile()));
        Assert.AreEqual(users.RootElement.GetArrayLength(), await context.ApiKeys.CountAsync());

        foreach (JsonElement user in users.RootElement.EnumerateArray())
        {
            string key = user.GetProperty("api_key").GetString()!;
            string app = user.GetProperty("app").GetString()!;

            ApiKey? stored = access.GetByHash(ApiKeyHasher.Hash(key));
            Assert.IsNotNull(stored, $"The key of {app} is not accepted.");
            Assert.AreEqual(app, stored.App);
            Assert.AreEqual(0, await context.ApiKeys.CountAsync(apiKey => apiKey.KeyHash == key), "A key is stored unhashed.");

            foreach (JsonProperty resource in user.GetProperty("endpoint_access").EnumerateObject())
            {
                foreach (JsonProperty method in resource.Value.EnumerateObject())
                {
                    Assert.AreEqual(
                        method.Value.GetBoolean(),
                        ApiKeyAuthorization.HasAccess(stored, $"/api/v1/{resource.Name}/1", method.Name.ToUpperInvariant()),
                        $"{app}: {method.Name} {resource.Name}");
                }
            }
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? key, string? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation(ApiKeyAuthorization.HeaderName, key);
        }

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        return await _client.SendAsync(request);
    }

    private static ApiKey CreateApiKey(string app, string key, params (string Resource, string Method)[] rights) => new()
    {
        App = app,
        KeyHash = ApiKeyHasher.Hash(key),
        Permissions = rights
            .Select(right => new ApiKeyPermission { Resource = right.Resource, Method = right.Method })
            .ToList(),
    };

    private static string FindLegacyUserFile()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CargoHUB.sln")))
        {
            directory = directory.Parent;
        }

        Assert.IsNotNull(directory, "The repository root was not found.");
        return Path.Combine(directory.FullName, "legacy", "data", "user.json");
    }
}
