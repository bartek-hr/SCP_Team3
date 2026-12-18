using System.Net;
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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Security;

// Checks the CORS allow-list and the security headers, both as plain configuration
// rules and through real requests that pass the real middleware in its production order.
[TestClass]
public sealed class HttpSecurityTests : DatabaseTest
{
    private const string ReaderKey = "test-reader-key";
    private const string AllowedOrigin = "https://allowed.example";
    private const string EvilOrigin = "https://evil.example";
    private const string CorsHeader = "Access-Control-Allow-Origin";
    private const string HstsHeader = "Strict-Transport-Security";
    private const string PermissionsPolicy = "camera=(), microphone=(), geolocation=()";

    private WebApplication _app = null!;
    private HttpClient _client = null!;

    protected override void SeedDatabase()
    {
        Context.Clients.Add(TestData.CreateClient(1));
        Context.ApiKeys.Add(new ApiKey
        {
            App = "reader",
            KeyHash = ApiKeyHasher.Hash(ReaderKey),
            Permissions = [new ApiKeyPermission { Resource = "clients", Method = "get" }],
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
    }

    [TestCleanup]
    public async Task StopApplicationAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    [TestMethod]
    public void ResolveAllowedOriginsNormalizesAndDeduplicates()
    {
        IConfiguration configuration = CreateConfiguration(
            " https://a.example/ ",
            "HTTPS://A.EXAMPLE",
            "https://b.example:443",
            "http://localhost:5263",
            "https://B.example/");

        string[] origins = HttpSecurityExtensions.ResolveAllowedOrigins(configuration);

        CollectionAssert.AreEqual(new[] { "https://a.example", "https://b.example", "http://localhost:5263" }, origins);
    }

    [TestMethod]
    public void ResolveAllowedOriginsReturnsNothingWhenMissingOrEmpty()
    {
        IConfiguration missing = new ConfigurationBuilder().AddInMemoryCollection().Build();
        IConfiguration empty = CreateConfiguration();

        Assert.AreEqual(0, HttpSecurityExtensions.ResolveAllowedOrigins(missing).Length);
        Assert.AreEqual(0, HttpSecurityExtensions.ResolveAllowedOrigins(empty).Length);
    }

    [DataTestMethod]
    [DataRow("*")]
    [DataRow("https://*.finalversion.dev")]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("ftp://example.com")]
    [DataRow("https://example.com/api")]
    [DataRow("https://example.com?a=1")]
    [DataRow("https://example.com#top")]
    [DataRow("https://user:pass@example.com")]
    public void ResolveAllowedOriginsRejectsInvalidEntries(string origin)
    {
        IConfiguration configuration = CreateConfiguration("https://valid.example", origin);

        InvalidOperationException exception = Assert.ThrowsException<InvalidOperationException>(
            () => HttpSecurityExtensions.ResolveAllowedOrigins(configuration));

        StringAssert.Contains(exception.Message, HttpSecurityExtensions.AllowedOriginsKey);
    }

    [TestMethod]
    public async Task PreflightWithoutKeyIsAnsweredForAnAllowedOriginAsync()
    {
        await StartAsync(Environments.Production, AllowedOrigin);

        HttpResponseMessage response = await SendPreflightAsync(AllowedOrigin);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        Assert.AreEqual(AllowedOrigin, GetHeader(response, CorsHeader));
        Assert.AreEqual("600", GetHeader(response, "Access-Control-Max-Age"));
        StringAssert.Contains(GetHeader(response, "Access-Control-Allow-Headers"), ApiKeyAuthorization.HeaderName);
    }

    [TestMethod]
    public async Task RealRequestFromAnAllowedOriginGetsTheOriginHeaderAsync()
    {
        await StartAsync(Environments.Production, AllowedOrigin);

        HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/api/v1/clients", ReaderKey, AllowedOrigin);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual(AllowedOrigin, GetHeader(response, CorsHeader));
    }

    [TestMethod]
    public async Task DisallowedOriginGetsNoOriginHeaderAsync()
    {
        await StartAsync(Environments.Production, AllowedOrigin);

        HttpResponseMessage preflight = await SendPreflightAsync(EvilOrigin);
        HttpResponseMessage real = await SendAsync(HttpMethod.Get, "/api/v1/clients", ReaderKey, EvilOrigin);

        Assert.AreEqual(HttpStatusCode.NoContent, preflight.StatusCode);
        Assert.IsNull(GetHeader(preflight, CorsHeader));
        Assert.AreEqual(HttpStatusCode.OK, real.StatusCode);
        Assert.IsNull(GetHeader(real, CorsHeader));
    }

    [TestMethod]
    public async Task EmptyAllowListInProductionAllowsNoBrowserOriginAsync()
    {
        await StartAsync(Environments.Production);

        HttpResponseMessage preflight = await SendPreflightAsync(EvilOrigin);
        HttpResponseMessage plain = await SendAsync(HttpMethod.Get, "/api/v1/clients", ReaderKey, origin: null);

        Assert.AreEqual(HttpStatusCode.NoContent, preflight.StatusCode);
        Assert.IsNull(GetHeader(preflight, CorsHeader));
        Assert.AreEqual(HttpStatusCode.OK, plain.StatusCode);
        Assert.IsNull(GetHeader(plain, CorsHeader));
    }

    [TestMethod]
    public async Task ApiResponsesCarryTheStrictSecurityHeadersAsync()
    {
        await StartAsync(Environments.Production, AllowedOrigin);

        HttpResponseMessage ok = await SendAsync(HttpMethod.Get, "/api/v1/clients", ReaderKey, origin: null);
        HttpResponseMessage unauthorized = await SendAsync(HttpMethod.Get, "/api/v1/clients", key: null, origin: null);
        HttpResponseMessage forbidden = await SendAsync(HttpMethod.Post, "/api/v1/clients", ReaderKey, origin: null);

        Assert.AreEqual(HttpStatusCode.OK, ok.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, forbidden.StatusCode);
        foreach (HttpResponseMessage response in new[] { ok, unauthorized, forbidden })
        {
            AssertBaselineHeaders(response);
            Assert.AreEqual("default-src 'none'; frame-ancestors 'none'", GetHeader(response, "Content-Security-Policy"));
        }
    }

    [DataTestMethod]
    [DataRow("/health/ready")]
    [DataRow("/swagger")]
    [DataRow("/docs/")]
    public async Task NonApiResponsesCarryTheFrameHeadersOnlyAsync(string path)
    {
        await StartAsync(Environments.Production, AllowedOrigin);

        HttpResponseMessage response = await SendAsync(HttpMethod.Get, path, key: null, origin: null);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        AssertBaselineHeaders(response);
        string? csp = GetHeader(response, "Content-Security-Policy");
        Assert.AreEqual("frame-ancestors 'none'", csp);
        Assert.IsFalse(csp?.Contains("default-src 'none'", StringComparison.Ordinal) is true);
    }

    [TestMethod]
    public async Task HstsIsSentOverHttpsInProductionAsync()
    {
        await StartAsync(Environments.Production, baseAddress: "https://localhost");

        HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/health/ready", key: null, origin: null);

        Assert.AreEqual("max-age=31536000", GetHeader(response, HstsHeader));
    }

    [TestMethod]
    public async Task HstsIsNotSentOverPlainHttpAsync()
    {
        await StartAsync(Environments.Production, baseAddress: "http://localhost");

        HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/health/ready", key: null, origin: null);

        Assert.IsNull(GetHeader(response, HstsHeader));
    }

    [TestMethod]
    public async Task HstsIsNotSentInDevelopmentAsync()
    {
        await StartAsync(Environments.Development, baseAddress: "https://localhost");

        HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/health/ready", key: null, origin: null);

        Assert.IsNull(GetHeader(response, HstsHeader));
    }

    // Starts the host with the same security setup and middleware order as Program.cs.
    // The configuration sources are cleared so the appsettings files never leak into a test.
    private async Task StartAsync(string environment, string? origin = null, string baseAddress = "http://localhost")
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(CreateSettings(origin is null ? [] : [origin]));
        builder.Services.AddHttpSecurity(builder.Configuration);
        builder.Services.AddSingleton<CargoHubDbContext>(Context);
        builder.Services.AddScoped<ApiKeyAccess>();
        builder.Services.AddScoped<ClientAccess>();
        builder.Services.AddScoped<ClientLogic>();
        builder.Services.AddScoped<OrderItemDataAccess>();
        builder.Services.AddScoped<OrderDataAccess>();
        builder.Services.AddScoped<ItemAccess>();
        builder.Services.AddScoped<OrderItemLogic>();

        _app = builder.Build();
        _app.UseHttpSecurity();
        _app.UseApiKeyAuthorization();
        _app.MapGet("/health/ready", () => "ready");
        _app.MapGet("/swagger", () => "swagger");
        _app.MapGet("/docs/", () => "docs");
        _app.MapDiscoveredRoutes();
        await _app.StartAsync();

        _client = _app.GetTestClient();
        _client.BaseAddress = new Uri(baseAddress);
    }

    private async Task<HttpResponseMessage> SendPreflightAsync(string origin)
    {
        // A browser never sends the API key on a preflight.
        using HttpRequestMessage request = new(HttpMethod.Options, "/api/v1/clients");
        request.Headers.TryAddWithoutValidation("Origin", origin);
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "GET");
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", ApiKeyAuthorization.HeaderName);
        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? key, string? origin)
    {
        using HttpRequestMessage request = new(method, path);
        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation(ApiKeyAuthorization.HeaderName, key);
        }

        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        return await _client.SendAsync(request);
    }

    private static IConfiguration CreateConfiguration(params string[] origins) =>
        new ConfigurationBuilder().AddInMemoryCollection(CreateSettings(origins)).Build();

    private static Dictionary<string, string?> CreateSettings(string[] origins)
    {
        Dictionary<string, string?> settings = [];
        for (int index = 0; index < origins.Length; index++)
        {
            settings[$"{HttpSecurityExtensions.AllowedOriginsKey}:{index}"] = origins[index];
        }

        return settings;
    }

    private static string? GetHeader(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out IEnumerable<string>? values) ? string.Join(", ", values) : null;

    private static void AssertBaselineHeaders(HttpResponseMessage response)
    {
        Assert.AreEqual("nosniff", GetHeader(response, "X-Content-Type-Options"));
        Assert.AreEqual("DENY", GetHeader(response, "X-Frame-Options"));
        Assert.AreEqual("no-referrer", GetHeader(response, "Referrer-Policy"));
        Assert.AreEqual(PermissionsPolicy, GetHeader(response, "Permissions-Policy"));
    }
}
