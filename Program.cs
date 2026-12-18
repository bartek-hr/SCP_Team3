using CargoHUB.Access;
using CargoHUB.Datasource;
using CargoHUB.Framework;
using CargoHUB.Logics;
using CargoHUB.Security;
using Microsoft.OpenApi;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.FileProviders;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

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

// Production traffic can reach the app only through the local nginx proxy, which
// sets the original scheme and client IP. App containers have no published ports.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin()
            .AllowAnyHeader()
            .AllowAnyMethod());
});

builder.Services.AddOpenApi("v1", options =>
{
    options.AddDocumentTransformer((doc, _, _) =>
    {
        doc.Info = new()
        {
            Title = "CargoHUB WMS",
            Version = "1.0",
        };

        // Gives Swagger and Scalar an Authorize button for the API_KEY header.
        var scheme = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = ApiKeyAuthorization.HeaderName,
            Description = "API key of the calling app.",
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

var app = builder.Build();

app.UseForwardedHeaders();
app.UseCors();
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
// The key for user management comes from the environment as well; without it nobody can manage users.
await app.Services.SyncAdminApiKeyAsync(builder.Configuration[AdminApiKey.EnvironmentVariable]);

app.MapGet("/swagger", () => Results.File(swaggerUiIndexPath, "text/html"))
    .ExcludeFromDescription();

app.MapGet("/health/ready", () => Results.Ok(new { status = "ready" }))
    .ExcludeFromDescription();

app.MapDiscoveredRoutes();

app.MapOpenApi("/openapi/{documentName}.json");   // -> /openapi/v1.json
app.MapScalarApiReference();                      // -> /scalar

await app.RunAsync();
