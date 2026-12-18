using System.Text.Json;
using CargoHUB.Access;
using CargoHUB.Logics;
using CargoHUB.Security;
using CargoHUB.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Handlers.V2;

[TestClass]
public sealed class UserHandlerTests : HandlerTest
{
    protected override void SeedDatabase()
    {
        Context.Roles.Add(TestData.CreateRole(1, "picker", ("orders", "get")));
        Context.Users.Add(TestData.CreateUser(1, "j.jansen", 1));
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
    }

    [TestMethod]
    public async Task GetRoutesReturnUsersWithoutTheirKeyAsync()
    {
        await using WebApplication app = CreateApplication();

        DefaultHttpContext list = await InvokeAsync(app, "/api/v2/users");
        Assert.AreEqual(200, list.Response.StatusCode);
        string listBody = await HttpContextTestHelpers.ReadResponseBodyAsync(list);
        StringAssert.Contains(listBody, "\"username\":\"j.jansen\"");
        Assert.IsFalse(listBody.Contains("api_key", StringComparison.Ordinal), listBody);

        DefaultHttpContext single = await InvokeAsync(app, "/api/v2/users/{id}", "1");
        Assert.AreEqual(200, single.Response.StatusCode);
        using JsonDocument json = await ReadJsonAsync(single);
        Assert.AreEqual("Jan Jansen", json.RootElement.GetProperty("display_name").GetString());
        Assert.AreEqual("j.jansen@example.com", json.RootElement.GetProperty("email").GetString());
        Assert.IsTrue(json.RootElement.GetProperty("is_active").GetBoolean());
        JsonElement role = json.RootElement.GetProperty("roles")[0];
        Assert.AreEqual(1, role.GetProperty("id").GetInt32());
        Assert.AreEqual("picker", role.GetProperty("name").GetString());
        Assert.IsFalse(json.RootElement.TryGetProperty("api_key_hash", out _));

        Assert.AreEqual(400, (await InvokeAsync(app, "/api/v2/users/{id}", "abc")).Response.StatusCode);
        Assert.AreEqual(404, (await InvokeAsync(app, "/api/v2/users/{id}", "999")).Response.StatusCode);
    }

    [TestMethod]
    public async Task PostReturnsTheUserWithItsKeyOnceAsync()
    {
        await using WebApplication app = CreateApplication();

        DefaultHttpContext response = await InvokeAsync(app, "/api/v2/users", method: "POST", body: """
            { "username": "P.Pieters", "display_name": "Piet Pieters", "role_ids": [1] }
            """);

        Assert.AreEqual(201, response.Response.StatusCode);
        using JsonDocument json = await ReadJsonAsync(response);
        int id = json.RootElement.GetProperty("id").GetInt32();
        Assert.AreEqual($"/api/v2/users/{id}", response.Response.Headers.Location.ToString());
        Assert.AreEqual("p.pieters", json.RootElement.GetProperty("username").GetString());
        Assert.AreEqual(JsonValueKind.Null, json.RootElement.GetProperty("email").ValueKind);
        string apiKey = json.RootElement.GetProperty("api_key").GetString()!;
        Assert.AreEqual(ApiKeyHasher.Hash(apiKey), Context.Users.AsNoTracking().Single(user => user.Id == id).ApiKeyHash);

        // The key is never shown again.
        string again = await HttpContextTestHelpers.ReadResponseBodyAsync(await InvokeAsync(app, "/api/v2/users/{id}", id.ToString()));
        Assert.IsFalse(again.Contains(apiKey, StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task InvalidAndDuplicateUsersGetProblemDetailsAsync()
    {
        await using WebApplication app = CreateApplication();

        await AssertProblemAsync(
            await InvokeAsync(app, "/api/v2/users", method: "POST", body: """{ "username": "p.pieters", "display_name": "Piet" }"""),
            400, "role_ids is required.");
        await AssertProblemAsync(
            await InvokeAsync(app, "/api/v2/users", method: "POST",
                body: """{ "username": "p.pieters", "display_name": "Piet", "role_ids": [7] }"""),
            400, "role_ids[0] 7 does not exist.");
        await AssertProblemAsync(
            await InvokeAsync(app, "/api/v2/users", method: "POST",
                body: """{ "username": "j.jansen", "display_name": "Jan", "role_ids": [] }"""),
            409, "A user with username j.jansen already exists.");
        Assert.AreEqual(1, Context.Users.Count());
    }

    [TestMethod]
    public async Task PutReplacesTheUserAndCanDeactivateItAsync()
    {
        await using WebApplication app = CreateApplication();

        DefaultHttpContext response = await InvokeAsync(app, "/api/v2/users/{id}", "1", method: "PUT", body: """
            { "username": "j.jansen", "display_name": "Jan J.", "email": "jan@example.com", "is_active": false, "role_ids": [] }
            """);

        Assert.AreEqual(200, response.Response.StatusCode);
        using JsonDocument json = await ReadJsonAsync(response);
        Assert.AreEqual("Jan J.", json.RootElement.GetProperty("display_name").GetString());
        Assert.IsFalse(json.RootElement.GetProperty("is_active").GetBoolean());
        Assert.AreEqual(0, json.RootElement.GetProperty("roles").GetArrayLength());

        Assert.AreEqual(404, (await InvokeAsync(app, "/api/v2/users/{id}", "999", method: "PUT",
            body: """{ "username": "someone", "display_name": "Someone", "role_ids": [] }""")).Response.StatusCode);
    }

    [TestMethod]
    public async Task RotatingTheKeyReturnsANewKeyAsync()
    {
        await using WebApplication app = CreateApplication();

        DefaultHttpContext response = await InvokeAsync(app, "/api/v2/users/{id}/api-key", "1", method: "POST");

        Assert.AreEqual(200, response.Response.StatusCode);
        using JsonDocument json = await ReadJsonAsync(response);
        Assert.AreEqual(1, json.RootElement.GetProperty("user_id").GetInt32());
        string apiKey = json.RootElement.GetProperty("api_key").GetString()!;
        Assert.AreEqual(ApiKeyHasher.Hash(apiKey), Context.Users.AsNoTracking().Single().ApiKeyHash);
        Assert.AreEqual(404, (await InvokeAsync(app, "/api/v2/users/{id}/api-key", "999", method: "POST")).Response.StatusCode);
    }

    [TestMethod]
    public async Task DeleteRemovesTheUserAsync()
    {
        await using WebApplication app = CreateApplication();

        Assert.AreEqual(200, (await InvokeAsync(app, "/api/v2/users/{id}", "1", method: "DELETE")).Response.StatusCode);
        Assert.AreEqual(404, (await InvokeAsync(app, "/api/v2/users/{id}", "1", method: "DELETE")).Response.StatusCode);
        Assert.AreEqual(0, Context.Users.Count());
    }

    private WebApplication CreateApplication() => CreateApplication(services =>
    {
        services.AddScoped<RoleAccess>();
        services.AddScoped<UserAccess>();
        services.AddScoped<UserLogic>();
    });
}
