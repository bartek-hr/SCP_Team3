using System.Text.Json;
using CargoHUB.Access;
using CargoHUB.Logics;
using CargoHUB.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Handlers.V2;

[TestClass]
public sealed class RoleHandlerTests : HandlerTest
{
    protected override void SeedDatabase()
    {
        Context.Roles.Add(TestData.CreateRole(1, "picker", ("orders", "get"), ("orders", "put")));
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
    }

    [TestMethod]
    public async Task GetRoutesReturnRolesWithTheirRightsAsync()
    {
        await using WebApplication app = CreateApplication();

        DefaultHttpContext list = await InvokeAsync(app, "/api/v2/roles");
        Assert.AreEqual(200, list.Response.StatusCode);
        using JsonDocument listJson = await ReadJsonAsync(list);
        Assert.AreEqual("picker", listJson.RootElement[0].GetProperty("name").GetString());

        DefaultHttpContext single = await InvokeAsync(app, "/api/v2/roles/{id}", "1");
        Assert.AreEqual(200, single.Response.StatusCode);
        using JsonDocument json = await ReadJsonAsync(single);
        JsonElement permission = json.RootElement.GetProperty("permissions")[1];
        Assert.AreEqual("orders", permission.GetProperty("resource").GetString());
        Assert.AreEqual("put", permission.GetProperty("method").GetString());
        Assert.IsTrue(json.RootElement.TryGetProperty("created_at", out _));

        Assert.AreEqual(400, (await InvokeAsync(app, "/api/v2/roles/{id}", "abc")).Response.StatusCode);
        Assert.AreEqual(404, (await InvokeAsync(app, "/api/v2/roles/{id}", "999")).Response.StatusCode);
    }

    [TestMethod]
    public async Task PostReturnsTheCreatedRoleWithItsLocationAsync()
    {
        await using WebApplication app = CreateApplication();

        DefaultHttpContext response = await InvokeAsync(app, "/api/v2/roles", method: "POST", body: """
            { "name": "Shift_Lead", "description": "Leads a shift", "permissions": [ { "resource": "transfers", "method": "POST" } ] }
            """);

        Assert.AreEqual(201, response.Response.StatusCode);
        using JsonDocument json = await ReadJsonAsync(response);
        int id = json.RootElement.GetProperty("id").GetInt32();
        Assert.AreEqual($"/api/v2/roles/{id}", response.Response.Headers.Location.ToString());
        Assert.AreEqual("shift_lead", json.RootElement.GetProperty("name").GetString());
        Assert.AreEqual("post", json.RootElement.GetProperty("permissions")[0].GetProperty("method").GetString());
        Assert.AreEqual(2, Context.Roles.Count());
    }

    [TestMethod]
    public async Task InvalidAndDuplicateRolesGetProblemDetailsAsync()
    {
        await using WebApplication app = CreateApplication();

        await AssertProblemAsync(
            await InvokeAsync(app, "/api/v2/roles", method: "POST", body: """{ "name": "guest" }"""),
            400, "permissions is required.");
        await AssertProblemAsync(
            await InvokeAsync(app, "/api/v2/roles", method: "POST", body: """{ "name": "picker", "permissions": [] }"""),
            409, "A role named picker already exists.");
        await AssertProblemAsync(
            await InvokeAsync(app, "/api/v2/roles", method: "POST", body: """{ "name": "guest", "permissions": [ null ] }"""),
            400, "permissions[0].resource is required.");
        Assert.AreEqual(400, (await InvokeAsync(app, "/api/v2/roles", method: "POST", body: "{")).Response.StatusCode);
    }

    [TestMethod]
    public async Task PutReplacesTheRoleAndReturnsItAsync()
    {
        await using WebApplication app = CreateApplication();

        DefaultHttpContext response = await InvokeAsync(app, "/api/v2/roles/{id}", "1", method: "PUT", body: """
            { "name": "picker", "permissions": [ { "resource": "inventories", "method": "put" } ] }
            """);

        Assert.AreEqual(200, response.Response.StatusCode);
        using JsonDocument json = await ReadJsonAsync(response);
        Assert.AreEqual(1, json.RootElement.GetProperty("permissions").GetArrayLength());
        Assert.AreEqual("inventories", json.RootElement.GetProperty("permissions")[0].GetProperty("resource").GetString());
        Assert.AreEqual(JsonValueKind.Null, json.RootElement.GetProperty("description").ValueKind);

        Assert.AreEqual(404, (await InvokeAsync(app, "/api/v2/roles/{id}", "999", method: "PUT",
            body: """{ "name": "guest", "permissions": [] }""")).Response.StatusCode);
    }

    [TestMethod]
    public async Task DeleteRemovesTheRoleAsync()
    {
        await using WebApplication app = CreateApplication();

        Assert.AreEqual(200, (await InvokeAsync(app, "/api/v2/roles/{id}", "1", method: "DELETE")).Response.StatusCode);
        Assert.AreEqual(404, (await InvokeAsync(app, "/api/v2/roles/{id}", "1", method: "DELETE")).Response.StatusCode);
        Assert.AreEqual(0, Context.Roles.Count());
    }

    [TestMethod]
    public async Task DeleteOfAnAssignedRoleGetsConflictProblemDetailsAsync()
    {
        Context.Users.Add(TestData.CreateUser(1, "j.jansen", 1));
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        await using WebApplication app = CreateApplication();

        await AssertProblemAsync(
            await InvokeAsync(app, "/api/v2/roles/{id}", "1", method: "DELETE"),
            409, "Role 1 is still assigned to users.");
        Assert.AreEqual(1, Context.Roles.Count());
    }

    private WebApplication CreateApplication() => CreateApplication(services =>
    {
        services.AddScoped<RoleAccess>();
        services.AddScoped<RoleLogic>();
    });
}
