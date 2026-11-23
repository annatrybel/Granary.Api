using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.Models.DatabaseModels;

namespace Granary.Api.IntegrationTests.Tests.Crud;

public sealed class PantryItemsCrudTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pełny cykl CRUD pozycji spiżarni po HTTP: dodanie, odczyt listy, aktualizacja, zużycie wraz z weryfikacją statystyk Zero-Waste oraz usunięcie drugiej pozycji.
    /// </summary>
    [Fact]
    public async Task PantryItems_FullHttpLifecycle_AddsUpdatesConsumesStatsAndDeletes()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var product1 = await Data.CreateProductAsync(name: "Jogurt LC");
        var product2 = await Data.CreateProductAsync(name: "Kefir LC");
        var expStr = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        // Act & Assert
        using var add1Resp = await client.PostAsJsonAsync("/api/pantry/items", new
        {
            productId = product1.Id,
            quantity = 2m,
            location = "Fridge",
            expirationDate = expStr
        });
        Assert.Equal(HttpStatusCode.OK, add1Resp.StatusCode);
        var item1Id = JsonElement.Parse(await add1Resp.Content.ReadAsStringAsync()).GetProperty("id").GetGuid();

        using var listResp = await client.GetAsync("/api/pantry/items?location=Fridge");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        Assert.Single(JsonElement.Parse(await listResp.Content.ReadAsStringAsync()).EnumerateArray());

        using var updateResp = await client.PutAsJsonAsync($"/api/pantry/items/{item1Id}", new
        {
            quantity = 5m,
            location = "Pantry",
            expirationDate = expStr
        });
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        Assert.Equal(5m, JsonElement.Parse(await updateResp.Content.ReadAsStringAsync()).GetProperty("quantity").GetDecimal());

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/pantry/items/{item1Id}/consume", null)).StatusCode);

        using var statsResp = await client.GetAsync("/api/pantry/items/stats");
        Assert.Equal(HttpStatusCode.OK, statsResp.StatusCode);
        var stats = JsonElement.Parse(await statsResp.Content.ReadAsStringAsync());
        Assert.Equal(1, stats.GetProperty("consumedCount").GetInt32());
        Assert.Equal(100m, stats.GetProperty("percentage").GetDecimal());

        using var add2Resp = await client.PostAsJsonAsync("/api/pantry/items", new
        {
            productId = product2.Id,
            quantity = 1m,
            location = "Fridge",
            expirationDate = expStr
        });
        Assert.Equal(HttpStatusCode.OK, add2Resp.StatusCode);
        var item2Id = JsonElement.Parse(await add2Resp.Content.ReadAsStringAsync()).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/pantry/items/{item2Id}")).StatusCode);
        await Persistence.AssertEntityDeletedAsync<PantryItem>(item2Id);
    }
}
