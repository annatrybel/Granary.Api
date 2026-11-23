using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.ShoppingLists;

public sealed class CreateShoppingListTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Utworzenie nowej niestandardowej listy zakupów zwraca 201 Created z obiektem podsumowania (IsMain = false).
    /// </summary>
    [Fact]
    public async Task CreateShoppingList_ValidName_Return201()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/shopping-lists", new
        {
            name = "Lista na przyjęcie"
        });

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Lista na przyjęcie", dto.GetProperty("name").GetString());
        Assert.False(dto.GetProperty("isMain").GetBoolean());
    }

    /// <summary>
    /// Pusta lub zbyt długa nazwa listy zakupów zwraca błąd walidacji 400 Validation.Failed.
    /// </summary>
    [Fact]
    public async Task CreateShoppingList_BlankName_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/shopping-lists", new
        {
            name = "   "
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response, "Name");
    }

    /// <summary>
    /// Anonimowe utworzenie listy zakupów zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task CreateShoppingList_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/shopping-lists", new
        {
            name = "Lista anonimowa"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}
