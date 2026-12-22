using CargoHUB.Access;
using CargoHUB.Datasource;
using CargoHUB.Framework;
using CargoHUB.Logics;
using CargoHUB.Security;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

// The key for personal data comes from the environment and is never stored in the repository.
PersonalDataCipher.Configure(
    Environment.GetEnvironmentVariable(PersonalDataCipher.EnvironmentVariable),
    builder.Environment.IsDevelopment());

var swaggerUiPath = Path.Combine(builder.Environment.ContentRootPath, "swagger-ui");
var swaggerUiIndexPath = Path.Combine(swaggerUiPath, "index.html");
var documentationPath = Path.Combine(builder.Environment.ContentRootPath, "docfx", "_site", "docs");
var apiReferencePath = Path.Combine(builder.Environment.ContentRootPath, "docfx", "_site", "api");

// A container mounts this directory as its only writable persistent storage. The
// development default preserves the existing local SQLite location.
var dataDirectory = builder.Configuration["DataDirectory"]
                    ?? Path.Combine(builder.Environment.ContentRootPath, "Datasource");
Directory.CreateDirectory(dataDirectory);

var databasePath = Path.Combine(dataDirectory, "data.sqlite");
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
                       ?? $"Data Source={databasePath}";

builder.Services.AddDbContext<CargoHubDbContext>(options =>
    options.UseSqlite(connectionString));
builder.Services.AddScoped<ApiKeyAccess>();
builder.Services.AddScoped<ClientAccess>();
builder.Services.AddScoped<ClientLogic>();
builder.Services.AddScoped<SupplierAccess>();
builder.Services.AddScoped<SupplierLogic>();
builder.Services.AddScoped<ItemTypeAccess>();
builder.Services.AddScoped<ItemTypeLogic>();
builder.Services.AddScoped<InventoryDataAccess>();
builder.Services.AddScoped<InventoryLogic>();
builder.Services.AddScoped<OrderDataAccess>();
builder.Services.AddScoped<OrderLogic>();
builder.Services.AddScoped<OrderItemDataAccess>();
builder.Services.AddScoped<OrderItemLogic>();
builder.Services.AddScoped<ShipmentDataAccess>();
builder.Services.AddScoped<ShipmentLogic>();
builder.Services.AddScoped<ShipmentItemDataAccess>();
builder.Services.AddScoped<ShipmentItemLogic>();
builder.Services.AddScoped<WarehouseAccess>();
builder.Services.AddScoped<WarehouseLogic>();
builder.Services.AddScoped<LocationAccess>();
builder.Services.AddScoped<LocationLogic>();
builder.Services.AddScoped<TransferAccess>();
builder.Services.AddScoped<TransferLogic>();
builder.Services.AddScoped<TransferItemAccess>();
builder.Services.AddScoped<TransferItemLogic>();
builder.Services.AddScoped<ItemLineAccess>();
builder.Services.AddScoped<ItemLineLogic>();
builder.Services.AddScoped<ItemGroupAccess>();
builder.Services.AddScoped<ItemGroupLogic>();
builder.Services.AddScoped<ItemAccess>();
builder.Services.AddScoped<ItemLogic>();
builder.Services.AddScoped<RoleAccess>();
builder.Services.AddScoped<RoleLogic>();
builder.Services.AddScoped<UserAccess>();
builder.Services.AddScoped<UserLogic>();

builder.Services.AddHttpSecurity(builder.Configuration);

Program.AddVersionedOpenApi(builder.Services);

var app = builder.Build();

app.UseHttpSecurity();
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(swaggerUiPath),
    RequestPath = string.Empty,
});
app.UseDocumentationFileServers(documentationPath, apiReferencePath);
// After CORS, so a browser preflight (which never carries the key) is answered first.
app.UseApiKeyAuthorization();

await app.Services.ApplyMigrationsAsync();
await app.Services.EncryptPersonalDataAsync();
await app.Services.SyncAdminApiKeyAsync(builder.Configuration[AdminApiKey.EnvironmentVariable]);

app.MapGet("/swagger", () => Results.File(swaggerUiIndexPath, "text/html"))
    .ExcludeFromDescription();

app.MapGet("/health/ready", () => Results.Ok(new { status = "ready" }))
    .ExcludeFromDescription();

app.MapDiscoveredRoutes();

app.MapOpenApi("/openapi/{documentName}.json");   // -> /openapi/v1.json, /openapi/v2.json
app.MapScalarApiReference(options => options
    .AddDocument("v1", "CargoHUB WMS V1", isDefault: true)
    .AddDocument("v2", "CargoHUB WMS V2"));       // -> /scalar

await app.RunAsync();

public partial class Program
{
    internal static IServiceCollection AddVersionedOpenApi(IServiceCollection services)
    {
        ConfigureOpenApiDocument(
            services,
            documentName: "v1",
            title: "CargoHUB WMS",
            version: "1.0",
            description: "Legacy-compatibele CargoHUB V1 API (/api/v1).");

        ConfigureOpenApiDocument(
            services,
            documentName: "v2",
            title: "CargoHUB WMS V2",
            version: "2.0",
            description: "CargoHUB V2 API (/api/v2), waaronder gebruikers- en rollenbeheer.");

        return services;
    }

    private static void ConfigureOpenApiDocument(
        IServiceCollection services,
        string documentName,
        string title,
        string version,
        string description)
    {
        services.AddOpenApi(documentName, options =>
        {
            // Keep each OpenAPI document strictly scoped to routes with matching GroupName (v1, v2, ...).
            options.ShouldInclude = apiDescription =>
                string.Equals(apiDescription.GroupName, documentName, StringComparison.Ordinal);

            options.AddDocumentTransformer((doc, _, _) =>
            {
                doc.Info = new()
                {
                    Title = title,
                    Version = version,
                    Description = description,
                };

                // Gives Swagger and Scalar an Authorize button for the API_KEY header.
                var scheme = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey,
                    In = ParameterLocation.Header,
                    Name = ApiKeyAuthorization.HeaderName,
                    Description = "API key of the calling app or admin portal.",
                };
                doc.Components ??= new OpenApiComponents();
                doc.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                doc.Components.SecuritySchemes["ApiKey"] = scheme;
                doc.Security ??= [];
                doc.Security.Add(new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference("ApiKey", doc)] = [],
                });
                return Task.CompletedTask;
            });
        });
    }
}
