using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.ShoppingLists;

public sealed class BulkTransferShoppingItemsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Masowe przeniesienie do spiżarni rozwiązuje produkty własne, sumuje istniejące partie w docelowej lokalizacji i usuwa przeniesione pozycje z listy.
    /// </summary>
    [Fact]
    public async Task BulkTransferShoppingItems_ValidItemsMergeIntoPantry_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync(name: "Jogurt");
        var existingBatch = await Data.CreatePantryItemAsync(user.Id, product.Id, quantity: 2m, location: StorageLocation.Fridge);
        var list = await Data.CreateShoppingListAsync(user.Id, isMain: true);
        var catalogItem = await Data.CreateShoppingListItemAsync(list.Id, productId: product.Id, name: product.Name, quantity: 3m);
        var freeTextItem = await Data.CreateShoppingListItemAsync(list.Id, productId: null, name: $"Serek_{Guid.NewGuid():N}"[..14], quantity: 1m);

        // Act
        using var response = await client.PostAsJsonAsync($"/api/shopping-lists/{list.Id}/items/bulk-transfer", new
        {
            itemIds = new[] { catalogItem.Id, freeTextItem.Id },
            destinationLocation = "Fridge",
            defaultExpirationDate = "2031-09-01"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Persistence.AssertEntityDeletedAsync<ShoppingListItem>(catalogItem.Id);
        await Persistence.AssertEntityDeletedAsync<ShoppingListItem>(freeTextItem.Id);

        var mergedQty = await Persistence.QueryAsync(db =>
            db.PantryItems.Where(p => p.Id == existingBatch.Id).Select(p => p.Quantity).SingleAsync());
        Assert.Equal(5m, mergedQty);

        var totalUserPantryCount = await Persistence.QueryAsync(db =>
            db.PantryItems.CountAsync(p => p.UserId == user.Id && p.Status == PantryItemStatus.Active));
        Assert.Equal(2, totalUserPantryCount);
    }

    /// <summary>
    /// Pusta kolekcja ItemIds w żądaniu transferu zwraca 400 ShoppingList.NoItemsSelected.
    /// </summary>
    [Fact]
    public async Task BulkTransferShoppingItems_EmptyItemIds_Return400()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var list = await Data.CreateShoppingListAsync(user.Id, isMain: true);

        // Act
        using var response = await client.PostAsJsonAsync($"/api/shopping-lists/{list.Id}/items/bulk-transfer", new
        {
            itemIds = Array.Empty<Guid>(),
            destinationLocation = "Fridge"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "ShoppingList.NoItemsSelected");
    }

    /// <summary>
    /// Próba przeniesienia pozycji z cudzej listy lub nieistniejących identyfikatorów zwraca 404 ShoppingListItem.NotFound.
    /// </summary>
    [Fact]
    public async Task BulkTransferShoppingItems_OtherUsersListOrMissingItems_Return404()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var ownersList = await Data.CreateShoppingListAsync(owner.Id, isMain: true);
        var ownersItem = await Data.CreateShoppingListItemAsync(ownersList.Id);

        // Act
        using var response = await otherClient.PostAsJsonAsync($"/api/shopping-lists/{ownersList.Id}/items/bulk-transfer", new
        {
            itemIds = new[] { ownersItem.Id },
            destinationLocation = "Pantry"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "ShoppingListItem.NotFound");
    }

    /// <summary>
    /// Przeniesienie pozycji katalogowej o zgodnej, lecz innej jednostce (1 kg dla produktu o jednostce bazowej g) przelicza ilość do jednostki produktu (1000 g).
    /// </summary>
    [Fact]
    public async Task BulkTransferShoppingItems_CompatibleUnitKgToG_ConvertsQuantityToProductUnit()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var flour = await Data.CreateProductAsync(name: $"Mąka_{Guid.NewGuid():N}"[..14], unit: "g");
        var list = await Data.CreateShoppingListAsync(user.Id, isMain: true);
        var shoppingItem = await Data.CreateShoppingListItemAsync(
            list.Id,
            productId: flour.Id,
            name: flour.Name,
            quantity: 1m,
            unit: "kg");

        // Act
        using var response = await client.PostAsJsonAsync($"/api/shopping-lists/{list.Id}/items/bulk-transfer", new
        {
            itemIds = new[] { shoppingItem.Id },
            destinationLocation = "Pantry",
            defaultExpirationDate = "2031-11-01"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var pantryItem = await Persistence.QueryAsync(db =>
            db.PantryItems.AsNoTracking().SingleAsync(p => p.UserId == user.Id && p.ProductId == flour.Id));
        Assert.Equal(1000m, pantryItem.Quantity);
    }

    /// <summary>
    /// Anonimowe masowe przeniesienie pozycji do spiżarni zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task BulkTransferShoppingItems_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync($"/api/shopping-lists/{Guid.NewGuid()}/items/bulk-transfer", new
        {
            itemIds = new[] { Guid.NewGuid() },
            destinationLocation = "Fridge"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}
