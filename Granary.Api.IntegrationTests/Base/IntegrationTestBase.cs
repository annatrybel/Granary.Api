using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Base;

[Collection(GranaryApiCollection.Name)]
public abstract class IntegrationTestBase : IAsyncLifetime
{
    private readonly EntityCleanupTracker _tracker = new();

    protected IntegrationTestBase(GranaryApiFactory factory)
    {
        Factory = factory;
        Data = new TestDataUtils(factory, _tracker);
        Persistence = new PersistenceAssert(factory);
    }

    protected GranaryApiFactory Factory { get; }

    protected TestDataUtils Data { get; }

    protected PersistenceAssert Persistence { get; }

    public virtual Task InitializeAsync()
    {
        Factory.ResetFakes();
        return Task.CompletedTask;
    }

    public virtual async Task DisposeAsync()
    {
        await CleanupTrackedEntitiesAsync();
    }

    protected HttpClient CreateAnonymousClient() => Factory.CreateAnonymousClient();

    protected Task<(HttpClient Client, ApplicationUser User)> CreateUserClientAsync(
        string language = "pl",
        Guid? dietId = null,
        bool expiryNotifications = true)
        => Data.CreateUserAsync(
            role: "User",
            language: language,
            expiryNotifications: expiryNotifications,
            dietId: dietId);

    protected Task<(HttpClient Client, ApplicationUser Admin)> CreateAdminClientAsync(string language = "pl")
        => Data.CreateAdminAsync(language);

    protected HttpClient CreateClientForUser(
        ApplicationUser user,
        string role = "User",
        WebApplicationFactory<Program>? customFactory = null,
        bool includeSecurityStamp = true)
    {
        var token = GranaryApiFactory.MintUserJwt(user, role, includeSecurityStamp: includeSecurityStamp);
        return Factory.CreateClientWithBearer(token, customFactory);
    }

    protected void TrackUser(Guid userId) => _tracker.UserIds.Add(userId);

    protected void TrackProduct(Guid productId) => _tracker.ProductIds.Add(productId);

    protected void TrackRecipe(Guid recipeId) => _tracker.RecipeIds.Add(recipeId);

    protected void TrackCategory(Guid categoryId) => _tracker.CategoryIds.Add(categoryId);

    protected void TrackShoppingList(Guid shoppingListId) => _tracker.ShoppingListIds.Add(shoppingListId);

    protected void TrackLanguage(Guid languageId) => _tracker.LanguageIds.Add(languageId);

    protected void TrackDietTranslation(Guid dietId, Guid languageId)
        => _tracker.DietTranslations.Add((dietId, languageId));

    protected void TrackCategoryTranslation(Guid categoryId, Guid languageId)
        => _tracker.CategoryTranslations.Add((categoryId, languageId));

    protected void TrackUiTranslationKey(string key)
        => _tracker.UiTranslationKeys.Add(key);

    private async Task CleanupTrackedEntitiesAsync()
    {
        if (_tracker.UserIds.Count == 0
            && _tracker.ProductIds.Count == 0
            && _tracker.RecipeIds.Count == 0
            && _tracker.CategoryIds.Count == 0
            && _tracker.ShoppingListIds.Count == 0
            && _tracker.LanguageIds.Count == 0
            && _tracker.DietTranslations.Count == 0
            && _tracker.CategoryTranslations.Count == 0
            && _tracker.UiTranslationKeys.Count == 0)
        {
            return;
        }

        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();

        var userIds = _tracker.UserIds.ToArray();
        var recipeIds = _tracker.RecipeIds.ToHashSet();
        var productIds = _tracker.ProductIds.ToHashSet();
        var categoryIds = _tracker.CategoryIds.ToArray();
        var shoppingListIds = _tracker.ShoppingListIds.ToHashSet();
        var languageIds = _tracker.LanguageIds.ToArray();

        if (userIds.Length > 0)
        {
            var userRecipeIds = await db.Recipes
                .Where(r => r.CreatedByUserId != null && userIds.Contains(r.CreatedByUserId.Value))
                .Select(r => r.Id)
                .ToListAsync();
            foreach (var id in userRecipeIds)
            {
                recipeIds.Add(id);
            }

            var userProductIds = await db.Products
                .Where(p => p.CreatedByUserId != null && userIds.Contains(p.CreatedByUserId.Value))
                .Select(p => p.Id)
                .ToListAsync();
            foreach (var id in userProductIds)
            {
                productIds.Add(id);
            }

            var userListIds = await db.ShoppingLists
                .Where(l => userIds.Contains(l.UserId))
                .Select(l => l.Id)
                .ToListAsync();
            foreach (var id in userListIds)
            {
                shoppingListIds.Add(id);
            }
        }

        if (recipeIds.Count > 0)
        {
            var recipeIdArray = recipeIds.ToArray();
            await db.UserRecipeInteractions.Where(x => recipeIdArray.Contains(x.RecipeId)).ExecuteDeleteAsync();
            await db.RecipeTranslations.Where(x => recipeIdArray.Contains(x.RecipeId)).ExecuteDeleteAsync();
            await db.RecipeIngredients.Where(x => recipeIdArray.Contains(x.RecipeId)).ExecuteDeleteAsync();
            await db.RecipeDiets.Where(x => recipeIdArray.Contains(x.RecipeId)).ExecuteDeleteAsync();
            await db.Recipes.Where(x => recipeIdArray.Contains(x.Id)).ExecuteDeleteAsync();
        }

        if (userIds.Length > 0)
        {
            await db.Notifications.Where(n => userIds.Contains(n.UserId)).ExecuteDeleteAsync();
            await db.DevicePushSubscriptions.Where(s => userIds.Contains(s.UserId)).ExecuteDeleteAsync();
            await db.PantryItems.Where(p => userIds.Contains(p.UserId)).ExecuteDeleteAsync();
            await db.UserRecipeInteractions.Where(x => userIds.Contains(x.UserId)).ExecuteDeleteAsync();
            await db.RefreshTokens.Where(r => userIds.Contains(r.UserId)).ExecuteDeleteAsync();
        }

        if (shoppingListIds.Count > 0)
        {
            var listIdArray = shoppingListIds.ToArray();
            await db.ShoppingListItems.Where(i => listIdArray.Contains(i.ShoppingListId)).ExecuteDeleteAsync();
            await db.ShoppingLists.Where(l => listIdArray.Contains(l.Id)).ExecuteDeleteAsync();
        }

        if (productIds.Count > 0)
        {
            var productIdArray = productIds.ToArray();
            await db.Notifications
                .Where(n => n.PantryItem != null && productIdArray.Contains(n.PantryItem.ProductId))
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.PantryItemId, (Guid?)null));
            await db.PantryItems.Where(p => productIdArray.Contains(p.ProductId)).ExecuteDeleteAsync();
            await db.ShoppingListItems.Where(i => i.ProductId != null && productIdArray.Contains(i.ProductId.Value)).ExecuteDeleteAsync();
            await db.RecipeIngredients.Where(ri => productIdArray.Contains(ri.ProductId)).ExecuteDeleteAsync();
            await db.ProductTranslations.Where(pt => productIdArray.Contains(pt.ProductId)).ExecuteDeleteAsync();
            await db.Products.Where(p => productIdArray.Contains(p.Id)).ExecuteDeleteAsync();
        }

        if (userIds.Length > 0)
        {
            await db.Users.Where(u => userIds.Contains(u.Id)).ExecuteDeleteAsync();
        }

        if (categoryIds.Length > 0)
        {
            await db.CategoryTranslations.Where(ct => categoryIds.Contains(ct.CategoryId)).ExecuteDeleteAsync();
            await db.Categories.Where(c => categoryIds.Contains(c.Id)).ExecuteDeleteAsync();
        }

        foreach (var (categoryId, langId) in _tracker.CategoryTranslations)
        {
            await db.CategoryTranslations
                .Where(ct => ct.CategoryId == categoryId && ct.LanguageId == langId)
                .ExecuteDeleteAsync();
        }

        foreach (var (dietId, langId) in _tracker.DietTranslations)
        {
            await db.DietTranslations
                .Where(dt => dt.DietId == dietId && dt.LanguageId == langId)
                .ExecuteDeleteAsync();
        }

        if (_tracker.UiTranslationKeys.Count > 0)
        {
            var keys = _tracker.UiTranslationKeys.ToArray();
            await db.UiTranslations.Where(t => keys.Contains(t.Key)).ExecuteDeleteAsync();
        }

        if (languageIds.Length > 0)
        {
            await db.UiTranslations.Where(t => languageIds.Contains(t.LanguageId)).ExecuteDeleteAsync();
            await db.ProductTranslations.Where(t => languageIds.Contains(t.LanguageId)).ExecuteDeleteAsync();
            await db.RecipeTranslations.Where(t => languageIds.Contains(t.LanguageId)).ExecuteDeleteAsync();
            await db.CategoryTranslations.Where(t => languageIds.Contains(t.LanguageId)).ExecuteDeleteAsync();
            await db.DietTranslations.Where(t => languageIds.Contains(t.LanguageId)).ExecuteDeleteAsync();
            await db.Languages.Where(l => languageIds.Contains(l.Id)).ExecuteDeleteAsync();
        }
    }
}
