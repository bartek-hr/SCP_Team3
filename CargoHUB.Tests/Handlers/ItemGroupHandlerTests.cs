using System.Text.Json;
using CargoHUB.Access;
using CargoHUB.Logics;
using CargoHUB.Models;
using CargoHUB.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CargoHUB.Tests.Handlers;

[TestClass]
public sealed class ItemGroupHandlerTests : HandlerTest
{
    // Same shape as the legacy POST /item_groups request body.
    private const string LegacyPostBody = """
        {
          "id": 9001,
          "name": "Test Group",
          "description": "Created by a test"
        }
        """;

    protected override void SeedDatabase()
    {
        Context.ItemLines.Add(TestData.CreateItemLine(1));
        Context.ItemGroups.AddRange(TestData.CreateItemGroup(1), TestData.CreateItemGroup(2, "Empty Group"));
        Context.Items.AddRange(
            TestData.CreateCatalogItem(1, itemLineId: 1, itemGroupId: 1),
            TestData.CreateCatalogItem(2, itemLineId: 1, itemGroupId: 1, code: "TST-ITEM-2"));
        Context.SaveChanges();
    }

    [TestMethod]
    public async Task GetRoutesReturnJsonAndExpectedErrorsAsync()
    {
        await using WebApplication app = CreateApplication();

        DefaultHttpContext list = await InvokeAsync(app, "/api/v1/item_groups");
        Assert.AreEqual(200, list.Response.StatusCode);
        using JsonDocument listJson = await ReadJsonAsync(list);
        Assert.AreEqual(2, listJson.RootElement.GetArrayLength());
        Assert.AreEqual("Electronics", listJson.RootElement[0].GetProperty("name").GetString());

        DefaultHttpContext single = await InvokeAsync(app, "/api/v1/item_groups/{id}", "2");
        Assert.AreEqual(200, single.Response.StatusCode);
        using JsonDocument singleJson = await ReadJsonAsync(single);
        Assert.AreEqual("Empty Group", singleJson.RootElement.GetProperty("name").GetString());
        Assert.IsTrue(singleJson.RootElement.TryGetProperty("created_at", out _));

        Assert.AreEqual(400, (await InvokeAsync(app, "/api/v1/item_groups/{id}", "abc")).Response.StatusCode);
        Assert.AreEqual(400, (await InvokeAsync(app, "/api/v1/item_groups/{id}", "0")).Response.StatusCode);
        Assert.AreEqual(404, (await InvokeAsync(app, "/api/v1/item_groups/{id}", "999")).Response.StatusCode);
    }

    [TestMethod]
    public async Task ItemsRouteListsTheItemIdsOfAnItemGroupAsync()
    {
        await using WebApplication app = CreateApplication();

        DefaultHttpContext items = await InvokeAsync(app, "/api/v1/item_groups/{id}/items", "1");
        Assert.AreEqual(200, items.Response.StatusCode);
        using JsonDocument json = await ReadJsonAsync(items);
        CollectionAssert.AreEqual(new[] { 1, 2 }, json.RootElement.EnumerateArray().Select(id => id.GetInt32()).ToArray());

        DefaultHttpContext empty = await InvokeAsync(app, "/api/v1/item_groups/{id}/items", "2");
        Assert.AreEqual(200, empty.Response.StatusCode);
        Assert.AreEqual("[]", await HttpContextTestHelpers.ReadResponseBodyAsync(empty));

        Assert.AreEqual(404, (await InvokeAsync(app, "/api/v1/item_groups/{id}/items", "999")).Response.StatusCode);
        Assert.AreEqual(400, (await InvokeAsync(app, "/api/v1/item_groups/{id}/items", "abc")).Response.StatusCode);
    }

    [TestMethod]
    public async Task CreateUpdateAndDeleteUseExpectedStatusesAsync()
    {
        await using WebApplication app = CreateApplication();

        Assert.AreEqual(201, (await InvokeAsync(app, "/api/v1/item_groups", body: LegacyPostBody, method: "POST")).Response.StatusCode);
        ItemGroup created = Context.ItemGroups.AsNoTracking().Single(itemGroup => itemGroup.Id == 9001);
        Assert.AreEqual("Test Group", created.Name);
        Assert.IsTrue(created.CreatedAt > TestData.UpdatedAt);
        Assert.AreEqual(409, (await InvokeAsync(app, "/api/v1/item_groups", body: LegacyPostBody, method: "POST")).Response.StatusCode);

        string body = JsonSerializer.Serialize(TestData.CreateItemGroup(name: "Renamed Group"));
        Assert.AreEqual(200, (await InvokeAsync(app, "/api/v1/item_groups/{id}", "1", body, "PUT")).Response.StatusCode);
        Assert.AreEqual("Renamed Group", Context.ItemGroups.AsNoTracking().Single(itemGroup => itemGroup.Id == 1).Name);
        Assert.AreEqual(404, (await InvokeAsync(app, "/api/v1/item_groups/{id}", "999", body, "PUT")).Response.StatusCode);
        Assert.AreEqual(400, (await InvokeAsync(app, "/api/v1/item_groups/{id}", "abc", body, "PUT")).Response.StatusCode);

        Assert.AreEqual(409, (await InvokeAsync(app, "/api/v1/item_groups/{id}", "1", method: "DELETE")).Response.StatusCode);
        Assert.AreEqual(200, (await InvokeAsync(app, "/api/v1/item_groups/{id}", "2", method: "DELETE")).Response.StatusCode);
        Assert.AreEqual(404, (await InvokeAsync(app, "/api/v1/item_groups/{id}", "2", method: "DELETE")).Response.StatusCode);
        Assert.AreEqual(400, (await InvokeAsync(app, "/api/v1/item_groups/{id}", "abc", method: "DELETE")).Response.StatusCode);
    }

    [TestMethod]
    public async Task InvalidRequestBodiesReturn400Async()
    {
        await using WebApplication app = CreateApplication();

        Assert.AreEqual(400, (await InvokeAsync(app, "/api/v1/item_groups", body: "{", method: "POST")).Response.StatusCode);
        Assert.AreEqual(400, (await InvokeAsync(app, "/api/v1/item_groups", body: "[]", method: "POST")).Response.StatusCode);
        Assert.AreEqual(400, (await InvokeAsync(app, "/api/v1/item_groups", body: "{\"description\":\"No name\"}", method: "POST")).Response.StatusCode);
        Assert.AreEqual(400, (await InvokeAsync(app, "/api/v1/item_groups/{id}", "1", "{", "PUT")).Response.StatusCode);
        Assert.AreEqual(2, Context.ItemGroups.Count());
    }

    private WebApplication CreateApplication() => CreateApplication(services => services
        .AddTransient<ItemAccess>()
        .AddTransient<ItemLineAccess>()
        .AddTransient<ItemGroupAccess>()
        .AddTransient<ItemTypeAccess>()
        .AddTransient<SupplierAccess>()
        .AddTransient<ItemLogic>()
        .AddTransient<ItemGroupLogic>());

    [TestMethod]
    public async Task ValidationErrorsExplainWhatIsWrongAsync()
    {
        await using WebApplication app = CreateApplication();

        await AssertProblemAsync(
            await InvokeAsync(app, "/api/v1/item_groups", body: "{}", method: "POST"), 400, "name is required.");
        await AssertProblemAsync(
            await InvokeAsync(app, "/api/v1/item_groups/{id}", "1", "{\"id\":2,\"name\":\"Other\"}", "PUT"),
            400, "id 2 in the body does not match id 1 in the URL.");
        await AssertProblemAsync(
            await InvokeAsync(app, "/api/v1/item_groups/{id}", "1", method: "DELETE"), 409, "Item group 1 still has items.");
    }
}
