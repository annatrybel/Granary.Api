using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.Enums;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.PantryItems;

public sealed class AddPantryItemTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Dodanie tego samego produktu do tej samej lokalizacji sumuje ilość w istniejącej partii zamiast tworzyć duplikat.
    /// </summary>
    [Fact]
    public async Task AddPantryItem_MergesIntoExistingActiveBatch_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync(unit: "ml");
        var existingBatch = await Data.CreatePantryItemAsync(
            user.Id,
            product.Id,
            quantity: 500m,
            location: StorageLocation.Fridge,
            expirationDate: new DateOnly(2031, 5, 10));

        // Act
        using var response = await client.PostAsJsonAsync("/api/pantry/items", new
        {
            productId = product.Id,
            quantity = 250m,
            location = "Fridge",
            expirationDate = "2031-05-20"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(existingBatch.Id, dto.GetProperty("id").GetGuid());
        Assert.Equal(750m, dto.GetProperty("quantity").GetDecimal());
    }

    /// <summary>
    /// Brak zarówno ProductId, jak i CustomProductName zwraca błąd walidacji 400 Pantry.ProductRequired.
    /// </summary>
    [Fact]
    public async Task AddPantryItem_MissingProductAndCustomName_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/pantry/items", new
        {
            quantity = 1m,
            location = "Fridge",
            expirationDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Pantry.ProductRequired");
    }

    /// <summary>
    /// Nieistniejące ProductId lub prywatny produkt innego użytkownika zwraca 404 Product.NotFound.
    /// </summary>
    [Fact]
    public async Task AddPantryItem_OtherUsersPrivateProduct_Return404()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var (_, otherOwner) = await CreateUserClientAsync();
        var privateProduct = await Data.CreateProductAsync(createdByUserId: otherOwner.Id);

        // Act
        using var response = await client.PostAsJsonAsync("/api/pantry/items", new
        {
            productId = privateProduct.Id,
            quantity = 1m,
            location = "Pantry",
            expirationDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Product.NotFound");
    }

    /// <summary>
    /// Anonimowe dodanie produktu do spiżarni zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task AddPantryItem_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/pantry/items", new
        {
            customProductName = "Masło",
            quantity = 1m,
            location = "Fridge",
            expirationDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Podanie nowego zewnętrznego adresu HTTP/HTTPS jako customImageUrl zwraca 400 Storage.ExternalUrlNotAllowed.
    /// </summary>
    [Fact]
    public async Task AddPantryItem_ExternalCustomImageUrl_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/pantry/items", new
        {
            customProductName = $"SsrfPantry_{Guid.NewGuid():N}"[..20],
            customImageUrl = "https://evil.example.com/payload.jpg",
            quantity = 1m,
            location = "Fridge",
            expirationDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Storage.ExternalUrlNotAllowed");
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }
}
