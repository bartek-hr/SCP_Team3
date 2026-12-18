using System.Text.Json;
using CargoHUB.Framework;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Handlers.V2;

[TestClass]
public sealed class UserManagementOpenApiTests
{
    // Until #82 splits the documents, the V2 routes are listed in the v1 document.
    [TestMethod]
    public async Task UserAndRoleRoutesDocumentTheirContractsAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        // A nonliteral name keeps XML-comment interceptors out of this test project.
        string documentName = "v1";
        builder.Services.AddOpenApi(documentName);
        await using WebApplication app = builder.Build();
        app.MapDiscoveredRoutes();
        app.MapOpenApi();
        await app.StartAsync();
        using HttpClient client = new() { BaseAddress = new Uri(app.Urls.Single()) };
        using JsonDocument document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        JsonElement paths = document.RootElement.GetProperty("paths");
        // Schemas are either inlined or referenced from components, depending on how often they are used.
        JsonElement? schemas = document.RootElement.TryGetProperty("components", out JsonElement components)
            ? components.GetProperty("schemas")
            : null;

        JsonElement created = ResolveSchema(schemas, paths.GetProperty("/api/v2/users").GetProperty("post")
            .GetProperty("responses").GetProperty("201").GetProperty("content").GetProperty("application/json").GetProperty("schema"));
        Assert.IsTrue(created.GetProperty("properties").TryGetProperty("api_key", out _));

        JsonElement user = ResolveSchema(schemas, paths.GetProperty("/api/v2/users/{id}").GetProperty("get")
            .GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema"));
        JsonElement userProperties = user.GetProperty("properties");
        Assert.IsTrue(userProperties.TryGetProperty("display_name", out _));
        Assert.IsFalse(userProperties.TryGetProperty("api_key", out _));
        Assert.IsFalse(userProperties.TryGetProperty("api_key_hash", out _));

        JsonElement request = ResolveSchema(schemas, paths.GetProperty("/api/v2/users").GetProperty("post")
            .GetProperty("requestBody").GetProperty("content").GetProperty("application/json").GetProperty("schema"));
        CollectionAssert.AreEquivalent(
            new[] { "username", "display_name", "email", "is_active", "role_ids" },
            request.GetProperty("properties").EnumerateObject().Select(property => property.Name).ToArray());

        Assert.IsTrue(paths.GetProperty("/api/v2/users/{id}/api-key").TryGetProperty("post", out _));
        JsonElement role = ResolveSchema(schemas, paths.GetProperty("/api/v2/roles/{id}").GetProperty("get")
            .GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema"));
        Assert.IsTrue(role.GetProperty("properties").TryGetProperty("permissions", out _));
    }

    private static JsonElement ResolveSchema(JsonElement? schemas, JsonElement schema) =>
        schema.TryGetProperty("$ref", out JsonElement reference)
            ? schemas!.Value.GetProperty(reference.GetString()!["#/components/schemas/".Length..])
            : schema;
}
