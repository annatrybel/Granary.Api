using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Services.Notifications;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Tests.E2e;

public sealed class OrphanProductCleanupE2eTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Produkt własny pozostaje chroniony przed usunięciem dopóki istnieje dowolne powiązanie (spiżarnia, lista zakupów, przepis lub historia &lt; 6 mies.) i zostaje automatycznie usunięty wraz z plikiem po usunięciu ostatniego odniesienia.
    /// </summary>
    [Fact]
    public async Task OrphanCleanup_RetainsReferencedProductAndDeletesUponLastReferenceRemoval()
    {
        // Arrange
        var baseNow = new DateTimeOffset(2031, 1, 10, 10, 0, 0, TimeSpan.Zero);
        Factory.TimeProvider.SetUtcNow(baseNow);

        var (userClient, user) = await CreateUserClientAsync();
        var (adminClient, _) = await CreateAdminClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();

        using var createCustomResp = await userClient.PostAsJsonAsync("/api/catalog-products/custom", new
        {
            name = $"SosOrphan_{Guid.NewGuid():N}"[..18],
            categoryId,
            defaultUnit = "szt.",
            defaultShelfLifeDays = 14,
            imageUrl = TestMediaBytes.TinyPngDataUri
        });
        Assert.Equal(HttpStatusCode.OK, createCustomResp.StatusCode);
        var createdProduct = JsonElement.Parse(await createCustomResp.Content.ReadAsStringAsync());
        var productId = createdProduct.GetProperty("id").GetGuid();
        var imageUrl = createdProduct.GetProperty("imageUrl").GetString()!;

        using var addPantryResp = await userClient.PostAsJsonAsync("/api/pantry/items", new
        {
            productId,
            quantity = 1m,
            location = "Fridge",
            expirationDate = baseNow.AddDays(5).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        });
        Assert.Equal(HttpStatusCode.OK, addPantryResp.StatusCode);
        var pantryItemId = JsonElement.Parse(await addPantryResp.Content.ReadAsStringAsync()).GetProperty("id").GetGuid();

        using var createRecipeResp = await userClient.PostAsJsonAsync("/api/recipes", new
        {
            title = "Przepis blokujący usunięcie",
            servings = 1,
            prepTimeMinutes = 10,
            steps = new[] { "Krok 1" },
            ingredients = new[]
            {
                new { productId, name = "Sos", quantity = "1 szt." }
            }
        });
        Assert.Equal(HttpStatusCode.OK, createRecipeResp.StatusCode);
        var recipeId = JsonElement.Parse(await createRecipeResp.Content.ReadAsStringAsync()).GetProperty("id").GetGuid();

        // Act & Assert — direct admin delete blocked while referenced
        using var blockedDeleteResp = await adminClient.DeleteAsync($"/api/admin/catalog-products/{productId}");
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            blockedDeleteResp,
            HttpStatusCode.Conflict,
            "Product.Conflict");

        // Consume pantry item -> still referenced by resolved history AND recipe
        Assert.Equal(HttpStatusCode.OK, (await userClient.PostAsync($"/api/pantry/items/{pantryItemId}/consume", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await userClient.DeleteAsync($"/api/recipes/{recipeId}")).StatusCode);
        await Persistence.AssertEntityExistsAsync<Product>(productId);

        // Advance past 6-month retention window -> history purge detaches last reference and cleans up orphan product + image
        Factory.TimeProvider.Advance(TimeSpan.FromDays(190));
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();
            var summary = await notificationService.ProcessDueExpiryAlertsAsync();
            Assert.True(summary.HistoryItemsPurged >= 1);
        }

        await Persistence.AssertEntityDeletedAsync<PantryItem>(pantryItemId);
        await Persistence.AssertEntityDeletedAsync<Product>(productId);
        Assert.Contains(Factory.FileStorage.DeletedPaths, p => imageUrl.EndsWith(p, StringComparison.Ordinal));
    }
}
