using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.ShoppingLists;

public sealed class GetMyShoppingListsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pierwsze pobranie list automatycznie tworzy Główną listę użytkownika i zwraca ją na pierwszej pozycji w języku zapytania.
    /// </summary>
    [Fact]
    public async Task GetMyShoppingLists_AutoProvisionsLocalizedMainListFirst_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        await Data.CreateShoppingListAsync(user.Id, name: "Lista na grilla", isMain: false);

        // Act
        using var response = await client.GetAsync("/api/shopping-lists?lang=en");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var lists = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        Assert.Single(lists);
        Assert.Equal("Lista na grilla", lists[0].GetProperty("name").GetString());
        Assert.False(lists[0].GetProperty("isMain").GetBoolean());
    }

    /// <summary>
    /// Użytkownik bez żadnych list zakupów otrzymuje automatycznie utworzoną Główną listę z lokalizacją nazwy.
    /// </summary>
    [Fact]
    public async Task GetMyShoppingLists_FirstReadProvisionsMainList_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.GetAsync("/api/shopping-lists?lang=en");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var lists = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        var main = Assert.Single(lists);
        Assert.True(main.GetProperty("isMain").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(main.GetProperty("name").GetString()));
    }

    /// <summary>
    /// Listy zakupów są ściśle izolowane per użytkownik: użytkownik A nie widzi list użytkownika B.
    /// </summary>
    [Fact]
    public async Task GetMyShoppingLists_UserIsolation_Return200()
    {
        // Arrange
        var (user1Client, user1) = await CreateUserClientAsync();
        var (_, user2) = await CreateUserClientAsync();
        var list1 = await Data.CreateShoppingListAsync(user1.Id, name: "Lista A", isMain: true);
        var list2 = await Data.CreateShoppingListAsync(user2.Id, name: "Lista B", isMain: true);

        // Act
        using var response = await user1Client.GetAsync("/api/shopping-lists");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var ids = JsonElement.Parse(await response.Content.ReadAsStringAsync())
            .EnumerateArray()
            .Select(l => l.GetProperty("id").GetGuid())
            .ToList();
        Assert.Contains(list1.Id, ids);
        Assert.DoesNotContain(list2.Id, ids);
    }

    /// <summary>
    /// Anonimowe pobranie list zakupów zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetMyShoppingLists_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/shopping-lists");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}
