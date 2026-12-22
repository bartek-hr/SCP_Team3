using System.Net;
using System.Reflection;
using System.Reflection.Emit;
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
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Framework;

[TestClass]
public sealed class ApiVersioningOpenApiTests : DatabaseTest
{
    private const string LegacyKey = "legacy-reader-key-0123456789-abcdef";
    private const string AdminKey = "admin-key-0123456789-abcdefghijklmnop";

    protected override void SeedDatabase()
    {
        Context.Clients.Add(TestData.CreateClient(1));
        Context.Roles.Add(TestData.CreateRole(1, "analyst", ("clients", "get")));
        Context.ApiKeys.Add(new ApiKey
        {
            App = "legacy_reader",
            KeyHash = ApiKeyHasher.Hash(LegacyKey),
            Permissions = [new ApiKeyPermission { Resource = "clients", Method = "get" }],
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
    }

    [TestMethod]
    public async Task OpenApiDocumentsStrictlySeparateV1AndV2RoutesAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        global::Program.AddVersionedOpenApi(builder.Services);
        await using WebApplication app = builder.Build();
        app.MapDiscoveredRoutes();
        app.MapGet("/ungrouped-check", () => Results.Ok());
        app.MapOpenApi("/openapi/{documentName}.json");
        await app.StartAsync();

        using HttpClient client = new() { BaseAddress = new Uri(app.Urls.Single()) };
        using JsonDocument v1 = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        using JsonDocument v2 = JsonDocument.Parse(await client.GetStringAsync("/openapi/v2.json"));

        string[] v1Paths = v1.RootElement.GetProperty("paths").EnumerateObject().Select(p => p.Name).ToArray();
        string[] v2Paths = v2.RootElement.GetProperty("paths").EnumerateObject().Select(p => p.Name).ToArray();

        Assert.IsTrue(v1Paths.Length > 0);
        Assert.IsTrue(v1Paths.All(path => path.StartsWith("/api/v1/", StringComparison.Ordinal)),
            "v1.json must contain only /api/v1/* paths.");
        Assert.IsFalse(v1Paths.Any(path => path.StartsWith("/api/v2/", StringComparison.Ordinal)),
            "v1.json must not contain /api/v2/* paths.");
        CollectionAssert.DoesNotContain(v1Paths, "/ungrouped-check");
        CollectionAssert.Contains(v1Paths, "/api/v1/clients");
        CollectionAssert.Contains(v1Paths, "/api/v1/orders");

        Assert.IsTrue(v2Paths.Length > 0);
        Assert.IsTrue(v2Paths.All(path => path.StartsWith("/api/v2/", StringComparison.Ordinal)),
            "v2.json must contain only /api/v2/* paths.");
        Assert.IsFalse(v2Paths.Any(path => path.StartsWith("/api/v1/", StringComparison.Ordinal)),
            "v2.json must not contain /api/v1/* paths.");
        CollectionAssert.DoesNotContain(v2Paths, "/ungrouped-check");
        CollectionAssert.Contains(v2Paths, "/api/v2/users");
        CollectionAssert.Contains(v2Paths, "/api/v2/users/{id}");
        CollectionAssert.Contains(v2Paths, "/api/v2/users/{id}/api-key");
        CollectionAssert.Contains(v2Paths, "/api/v2/roles");
        CollectionAssert.Contains(v2Paths, "/api/v2/roles/{id}");

        AssertDocumentMetadataAndAuth(v1.RootElement, "CargoHUB WMS", "1.0");
        AssertDocumentMetadataAndAuth(v2.RootElement, "CargoHUB WMS V2", "2.0");

        // Verify auth error codes are documented on both V1 and V2 operations.
        JsonElement v1GetClientsResponses = v1.RootElement.GetProperty("paths")
            .GetProperty("/api/v1/clients").GetProperty("get").GetProperty("responses");
        Assert.IsTrue(v1GetClientsResponses.TryGetProperty("401", out _));
        Assert.IsTrue(v1GetClientsResponses.TryGetProperty("403", out _));

        JsonElement v2GetUsersResponses = v2.RootElement.GetProperty("paths")
            .GetProperty("/api/v2/users").GetProperty("get").GetProperty("responses");
        Assert.IsTrue(v2GetUsersResponses.TryGetProperty("401", out _));
        Assert.IsTrue(v2GetUsersResponses.TryGetProperty("403", out _));
    }

    [TestMethod]
    public async Task DiscoveredEndpointsCarryMatchingVersionGroupNamesAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production,
        });
        await using WebApplication app = builder.Build();
        app.MapDiscoveredRoutes();

        RouteEndpoint[] endpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();

        RouteEndpoint v1Endpoint = endpoints.Single(e =>
            e.RoutePattern.RawText == "/api/v1/clients" &&
            e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("GET") == true);
        RouteEndpoint v2Endpoint = endpoints.Single(e =>
            e.RoutePattern.RawText == "/api/v2/users" &&
            e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("GET") == true);

        Assert.AreEqual("v1", v1Endpoint.Metadata.GetMetadata<IEndpointGroupNameMetadata>()?.EndpointGroupName);
        Assert.AreEqual("v2", v2Endpoint.Metadata.GetMetadata<IEndpointGroupNameMetadata>()?.EndpointGroupName);
    }

    [TestMethod]
    public async Task V1EndpointsKeepWorkingAlongsideV2EndpointsAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<CargoHubDbContext>(Context);
        builder.Services.AddScoped<ApiKeyAccess>();
        builder.Services.AddScoped<ClientAccess>();
        builder.Services.AddScoped<OrderDataAccess>();
        builder.Services.AddScoped<ClientLogic>();
        builder.Services.AddScoped<RoleAccess>();
        builder.Services.AddScoped<RoleLogic>();
        builder.Services.AddScoped<UserAccess>();
        builder.Services.AddScoped<UserLogic>();
        await using WebApplication app = builder.Build();
        await app.Services.SyncAdminApiKeyAsync(AdminKey);
        app.UseApiKeyAuthorization();
        app.MapDiscoveredRoutes();
        await app.StartAsync();

        using HttpClient client = app.GetTestClient();

        // Missing API key gives 401 on both V1 and V2.
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/clients/1")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v2/users")).StatusCode);

        // Legacy key still accesses V1 normally and is rejected on V2.
        using HttpResponseMessage v1Response = await SendWithKeyAsync(client, "/api/v1/clients/1", LegacyKey);
        Assert.AreEqual(HttpStatusCode.OK, v1Response.StatusCode);
        using JsonDocument clientJson = JsonDocument.Parse(await v1Response.Content.ReadAsStringAsync());
        Assert.AreEqual(1, clientJson.RootElement.GetProperty("id").GetInt32());
        Assert.AreEqual("Test Client", clientJson.RootElement.GetProperty("name").GetString());
        Assert.AreEqual(HttpStatusCode.Forbidden, (await SendWithKeyAsync(client, "/api/v2/users", LegacyKey)).StatusCode);

        // Admin key accesses V2 normally and is rejected on V1.
        using HttpResponseMessage v2Response = await SendWithKeyAsync(client, "/api/v2/roles", AdminKey);
        Assert.AreEqual(HttpStatusCode.OK, v2Response.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await SendWithKeyAsync(client, "/api/v1/clients/1", AdminKey)).StatusCode);
    }

    [TestMethod]
    public async Task SameOperationIdIsAllowedAcrossDifferentVersionsAsync()
    {
        Assembly assembly = BuildHandlerAssembly(
            ("GetV1", "/items-check", 1, "getItemsCheck"),
            ("GetV2", "/items-check", 2, "getItemsCheck"));

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production,
        });
        await using WebApplication app = builder.Build();
        app.MapDiscoveredRoutes(assembly);

        string[] routes = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText ?? string.Empty)
            .ToArray();

        CollectionAssert.AreEquivalent(new[] { "/api/v1/items-check", "/api/v2/items-check" }, routes);
    }

    [TestMethod]
    public async Task DuplicateOperationIdWithinSameVersionThrowsAsync()
    {
        Assembly assembly = BuildHandlerAssembly(
            ("GetA", "/items-a", 2, "duplicateOp"),
            ("GetB", "/items-b", 2, "duplicateOp"));

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production,
        });
        await using WebApplication app = builder.Build();

        InvalidOperationException exception = Assert.ThrowsException<InvalidOperationException>(
            () => app.MapDiscoveredRoutes(assembly));
        StringAssert.Contains(exception.Message, "duplicateOp");
        StringAssert.Contains(exception.Message, "v2");
    }

    [TestMethod]
    public async Task V2HandlerWithoutExplicitV2VersionThrowsAsync()
    {
        Assembly assembly = BuildSingleHandlerAssembly(
            "CargoHUB.Handlers.V2.MisplacedVersionHandler",
            "GetOops",
            "/oops",
            version: 1,
            "getOops");

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production,
        });
        await using WebApplication app = builder.Build();

        InvalidOperationException exception = Assert.ThrowsException<InvalidOperationException>(
            () => app.MapDiscoveredRoutes(assembly));
        StringAssert.Contains(exception.Message, "CargoHUB.Handlers.V2.MisplacedVersionHandler");
        StringAssert.Contains(exception.Message, "version: 2");
    }

    private static void AssertDocumentMetadataAndAuth(JsonElement root, string expectedTitle, string expectedVersion)
    {
        JsonElement info = root.GetProperty("info");
        Assert.AreEqual(expectedTitle, info.GetProperty("title").GetString());
        Assert.AreEqual(expectedVersion, info.GetProperty("version").GetString());
        Assert.IsFalse(string.IsNullOrWhiteSpace(info.GetProperty("description").GetString()));

        JsonElement apiKeyScheme = root.GetProperty("components").GetProperty("securitySchemes").GetProperty("ApiKey");
        Assert.AreEqual("apiKey", apiKeyScheme.GetProperty("type").GetString());
        Assert.AreEqual("header", apiKeyScheme.GetProperty("in").GetString());
        Assert.AreEqual(ApiKeyAuthorization.HeaderName, apiKeyScheme.GetProperty("name").GetString());

        bool hasSecurityRequirement = root.GetProperty("security").EnumerateArray()
            .Any(requirement => requirement.TryGetProperty("ApiKey", out _));
        Assert.IsTrue(hasSecurityRequirement, "Document must declare the ApiKey security requirement.");
    }

    private static async Task<HttpResponseMessage> SendWithKeyAsync(HttpClient client, string path, string key)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation(ApiKeyAuthorization.HeaderName, key);
        return await client.SendAsync(request);
    }

    private static Assembly BuildHandlerAssembly(params (string Name, string Route, int Version, string OperationId)[] routes)
    {
        AssemblyName assemblyName = new($"DynamicHandlers_{Guid.NewGuid():N}");
        AssemblyBuilder assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(assemblyName, AssemblyBuilderAccess.Run);
        ModuleBuilder moduleBuilder = assemblyBuilder.DefineDynamicModule("Main");
        ConstructorInfo getCtor = typeof(GetAttribute).GetConstructor([typeof(string), typeof(int)])!;
        ConstructorInfo describeCtor = typeof(DescribeAttribute).GetConstructor([typeof(string)])!;
        PropertyInfo operationIdProp = typeof(DescribeAttribute).GetProperty(nameof(DescribeAttribute.OperationId))!;
        MethodInfo okMethod = typeof(Response).GetMethod(nameof(Response.Ok), Type.EmptyTypes)!;

        foreach (IGrouping<int, (string Name, string Route, int Version, string OperationId)> versionGroup in routes.GroupBy(route => route.Version))
        {
            string typeName = versionGroup.Key == 1
                ? "CargoHUB.Handlers.DynamicV1Handler"
                : $"CargoHUB.Handlers.V{versionGroup.Key}.DynamicV{versionGroup.Key}Handler";
            TypeBuilder typeBuilder = moduleBuilder.DefineType(
                typeName,
                TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);

            foreach (var (name, route, version, operationId) in versionGroup)
            {
                MethodBuilder method = typeBuilder.DefineMethod(
                    name,
                    MethodAttributes.Public | MethodAttributes.Static,
                    typeof(Response),
                    Type.EmptyTypes);
                method.SetCustomAttribute(new CustomAttributeBuilder(getCtor, [route, version]));
                method.SetCustomAttribute(new CustomAttributeBuilder(
                    describeCtor,
                    [$"Summary for {name}."],
                    [operationIdProp],
                    [operationId]));

                ILGenerator il = method.GetILGenerator();
                il.Emit(OpCodes.Call, okMethod);
                il.Emit(OpCodes.Ret);
            }

            typeBuilder.CreateType();
        }

        return assemblyBuilder;
    }

    private static Assembly BuildSingleHandlerAssembly(string typeName, string methodName, string route, int version, string operationId)
    {
        AssemblyName assemblyName = new($"DynamicHandlers_{Guid.NewGuid():N}");
        AssemblyBuilder assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(assemblyName, AssemblyBuilderAccess.Run);
        ModuleBuilder moduleBuilder = assemblyBuilder.DefineDynamicModule("Main");
        TypeBuilder typeBuilder = moduleBuilder.DefineType(
            typeName,
            TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);

        ConstructorInfo getCtor = typeof(GetAttribute).GetConstructor([typeof(string), typeof(int)])!;
        ConstructorInfo describeCtor = typeof(DescribeAttribute).GetConstructor([typeof(string)])!;
        PropertyInfo operationIdProp = typeof(DescribeAttribute).GetProperty(nameof(DescribeAttribute.OperationId))!;
        MethodInfo okMethod = typeof(Response).GetMethod(nameof(Response.Ok), Type.EmptyTypes)!;

        MethodBuilder method = typeBuilder.DefineMethod(
            methodName,
            MethodAttributes.Public | MethodAttributes.Static,
            typeof(Response),
            Type.EmptyTypes);
        method.SetCustomAttribute(new CustomAttributeBuilder(getCtor, [route, version]));
        method.SetCustomAttribute(new CustomAttributeBuilder(
            describeCtor,
            [$"Summary for {methodName}."],
            [operationIdProp],
            [operationId]));

        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Call, okMethod);
        il.Emit(OpCodes.Ret);

        typeBuilder.CreateType();
        return assemblyBuilder;
    }
}
