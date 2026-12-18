using System.Net;
using System.Net.Http.Json;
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
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Security;

// Sends real HTTP requests through the API key middleware to the V2 user management routes.
[TestClass]
public sealed class UserManagementAccessTests : DatabaseTest
{
    private const string AdminKey = "admin-key-0123456789-abcdefghijklmnop";
    private const string LegacyKey = "legacy-facility-key-0123456789-abcdef";

    private WebApplication _app = null!;
    private HttpClient _client = null!;

    protected override void SeedDatabase()
    {
        Context.ApiKeys.Add(new ApiKey
        {
            App = "facility_management",
            KeyHash = ApiKeyHasher.Hash(LegacyKey),
            Permissions = [new ApiKeyPermission { Resource = "clients", Method = "get" }],
        });
        Context.Roles.Add(TestData.CreateRole(1, "analyst", ("clients", "get")));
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
        builder.Services.AddScoped<RoleAccess>();
        builder.Services.AddScoped<RoleLogic>();
        builder.Services.AddScoped<UserAccess>();
        builder.Services.AddScoped<UserLogic>();
        _app = builder.Build();
        await _app.Services.SyncAdminApiKeyAsync(AdminKey);
        _app.UseApiKeyAuthorization();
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
    public async Task TheAdminKeyManagesUsersAndRolesAsync()
    {
        HttpResponseMessage created = await SendAsync(HttpMethod.Post, "/api/v2/users", AdminKey,
            new { username = "p.pieters", display_name = "Piet Pieters", role_ids = new[] { 1 } });
        Assert.AreEqual(HttpStatusCode.Created, created.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, "/api/v2/users", AdminKey)).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, "/api/v2/roles/1", AdminKey)).StatusCode);
        Assert.AreEqual(HttpStatusCode.Created, (await SendAsync(HttpMethod.Post, "/api/v2/roles", AdminKey,
            new { name = "guest", permissions = Array.Empty<object>() })).StatusCode);
    }

    [DataTestMethod]
    [DataRow("GET", "/api/v2/users")]
    [DataRow("POST", "/api/v2/users")]
    [DataRow("GET", "/api/v2/roles")]
    [DataRow("DELETE", "/api/v2/roles/1")]
    public async Task LegacyKeysCannotManageUsersAsync(string method, string path)
    {
        HttpResponseMessage response = await SendAsync(new HttpMethod(method), path, LegacyKey);

        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.AreEqual(1, Context.Roles.Count());
    }

    [TestMethod]
    public async Task RequestsWithoutAKeyGet401Async()
    {
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Get, "/api/v2/users", key: null)).StatusCode);
    }

    // The roles of a user are enforced in #87. Until then a personal key opens nothing.
    [TestMethod]
    public async Task APersonalKeyIsNotAcceptedYetAsync()
    {
        HttpResponseMessage created = await SendAsync(HttpMethod.Post, "/api/v2/users", AdminKey,
            new { username = "p.pieters", display_name = "Piet Pieters", role_ids = new[] { 1 } });
        using JsonDocument json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        string personalKey = json.RootElement.GetProperty("api_key").GetString()!;

        Assert.AreEqual(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Get, "/api/v2/users", personalKey)).StatusCode);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? key, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation(ApiKeyAuthorization.HeaderName, key);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await _client.SendAsync(request);
    }
}
