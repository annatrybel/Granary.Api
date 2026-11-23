using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.Models.DatabaseModels;

namespace Granary.Api.IntegrationTests.Tests.Crud;

public sealed class ShoppingListsCrudTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pełny cykl CRUD list zakupów po HTTP: automatyczna lista główna, utworzenie dodatkowej listy (201), dodanie pojedyncze i hurtowe (201), odczyt szczegółów, edycja pozycji, usunięcie pozycji oraz usunięcie dodatkowej listy.
    /// </summary>
    [Fact]
    public async Task ShoppingLists_FullHttpLifecycle_CreatesAddsUpdatesAndDeletesList()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync(name: "Twaróg LC");

        // Act & Assert
        using var initialListsResp = await client.GetAsync("/api/shopping-lists");
        Assert.Equal(HttpStatusCode.OK, initialListsResp.StatusCode);
        var mainList = Assert.Single(JsonElement.Parse(await initialListsResp.Content.ReadAsStringAsync()).EnumerateArray());
        Assert.True(mainList.GetProperty("isMain").GetBoolean());

        using var createListResp = await client.PostAsJsonAsync("/api/shopping-lists", new { name = "Lista Wyjazdowa" });
        Assert.Equal(HttpStatusCode.Created, createListResp.StatusCode);
        var secondaryListId = JsonElement.Parse(await createListResp.Content.ReadAsStringAsync()).GetProperty("id").GetGuid();

        using var addSingleResp = await client.PostAsJsonAsync($"/api/shopping-lists/{secondaryListId}/items", new
        {
            productId = product.Id,
            quantity = 2m,
            unit = "szt."
        });
        Assert.Equal(HttpStatusCode.Created, addSingleResp.StatusCode);
        var item1Id = JsonElement.Parse(await addSingleResp.Content.ReadAsStringAsync()).GetProperty("id").GetGuid();

        using var addBulkResp = await client.PostAsJsonAsync($"/api/shopping-lists/{secondaryListId}/items/bulk", new object[]
        {
            new { customName = "Kawa", quantity = 1m, unit = "opak." }
        });
        Assert.Equal(HttpStatusCode.Created, addBulkResp.StatusCode);
        Assert.Equal(1, await addBulkResp.Content.ReadFromJsonAsync<int>());

        using var detailResp = await client.GetAsync($"/api/shopping-lists/{secondaryListId}");
        Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);
        Assert.Equal(2, JsonElement.Parse(await detailResp.Content.ReadAsStringAsync()).GetProperty("items").GetArrayLength());

        using var updateItemResp = await client.PutAsJsonAsync($"/api/shopping-lists/{secondaryListId}/items/{item1Id}", new
        {
            quantity = 4m,
            isBought = true
        });
        Assert.Equal(HttpStatusCode.OK, updateItemResp.StatusCode);
        Assert.True(JsonElement.Parse(await updateItemResp.Content.ReadAsStringAsync()).GetProperty("isBought").GetBoolean());

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/shopping-lists/{secondaryListId}/items/{item1Id}")).StatusCode);
        await Persistence.AssertEntityDeletedAsync<ShoppingListItem>(item1Id);

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/shopping-lists/{secondaryListId}")).StatusCode);
        await Persistence.AssertEntityDeletedAsync<ShoppingList>(secondaryListId);
    }
}
