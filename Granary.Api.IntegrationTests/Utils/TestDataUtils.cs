using System.Collections.Concurrent;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Enums;
using Granary.Api.Services.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Utils;

public sealed record SeededRefreshToken(RefreshToken Row, string RawToken);

public sealed class TestDataUtils(GranaryApiFactory factory, EntityCleanupTracker tracker)
{
    private static readonly ConcurrentDictionary<string, Guid> RoleIdCache = new(StringComparer.Ordinal);

    public async Task<(HttpClient Client, ApplicationUser User)> CreateUserAsync(
        string role = "User",
        string language = "pl",
        bool emailConfirmed = true,
        bool expiryNotifications = true,
        Guid? dietId = null,
        string? userName = null,
        string? email = null,
        bool darkMode = false)
    {
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var resolvedEmail = (email ?? $"user-{suffix}@granary.test").Trim().ToLowerInvariant();
        var resolvedUserName = (userName ?? $"user_{suffix}").Trim();

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = resolvedEmail,
            NormalizedEmail = resolvedEmail.ToUpperInvariant(),
            UserName = resolvedUserName,
            NormalizedUserName = resolvedUserName.ToUpperInvariant(),
            EmailConfirmed = emailConfirmed,
            SecurityStamp = Guid.NewGuid().ToString(),
            ConcurrencyStamp = Guid.NewGuid().ToString(),
            LockoutEnabled = true,
            Language = language,
            ExpiryNotifications = expiryNotifications,
            DietId = dietId,
            DarkMode = darkMode
        };

        var roleId = await GetRoleIdAsync(role);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
            db.Users.Add(user);
            db.UserRoles.Add(new IdentityUserRole<Guid>
            {
                UserId = user.Id,
                RoleId = roleId
            });
            await db.SaveChangesAsync();
        }

        tracker.UserIds.Add(user.Id);

        var jwt = GranaryApiFactory.MintUserJwt(user, role, includeSecurityStamp: true);
        var client = factory.CreateClientWithBearer(jwt);
        return (client, user);
    }

    public Task<(HttpClient Client, ApplicationUser Admin)> CreateAdminAsync(string language = "pl")
        => CreateUserAsync(role: "Administrator", language: language);

    public async Task<ApplicationUser> CreatePasswordUserAsync(
        string password,
        string role = "User",
        bool emailConfirmed = true,
        bool lockedOut = false,
        string? email = null,
        string? userName = null)
    {
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var resolvedEmail = (email ?? $"pwd-{suffix}@granary.test").Trim().ToLowerInvariant();
        var resolvedUserName = (userName ?? $"pwd_{suffix}").Trim();

        var nowOffset = factory.TimeProvider.GetUtcNow();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = resolvedEmail,
            UserName = resolvedUserName,
            EmailConfirmed = emailConfirmed,
            LockoutEnabled = true,
            LockoutEnd = lockedOut ? nowOffset.AddMinutes(15) : null
        };

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var createResult = await userManager.CreateAsync(user, password);
            if (!createResult.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Failed to create password test user: {string.Join(", ", createResult.Errors.Select(e => e.Description))}");
            }

            await userManager.AddToRoleAsync(user, role);
        }

        tracker.UserIds.Add(user.Id);
        return user;
    }

    public async Task<Guid> GetRoleIdAsync(string roleName)
    {
        var cacheKey = $"{factory.ConnectionString}|{roleName}";
        if (RoleIdCache.TryGetValue(cacheKey, out var cachedId))
        {
            return cachedId;
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        var roleId = await db.Roles
            .Where(r => r.Name == roleName)
            .Select(r => r.Id)
            .FirstAsync();

        RoleIdCache[cacheKey] = roleId;
        return roleId;
    }

    public async Task<Guid> GetCategoryIdAsync(bool isPantryStaple = false)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        return await db.Categories
            .Where(c => c.IsPantryStaple == isPantryStaple)
            .OrderBy(c => c.DisplayOrder)
            .Select(c => c.Id)
            .FirstAsync();
    }

    public async Task<Guid> GetDietIdAsync(string code = "vegan")
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        return await db.Diets
            .Where(d => d.Code == code)
            .Select(d => d.Id)
            .FirstAsync();
    }

    public async Task<Guid> GetLanguageIdAsync(string code = "en")
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        return await db.Languages
            .Where(l => l.Code == code)
            .Select(l => l.Id)
            .FirstAsync();
    }

    public async Task<Category> CreateCategoryAsync(
        string? name = null,
        int displayOrder = 999,
        bool isPantryStaple = false,
        string? imageUrl = null)
    {
        var category = new Category
        {
            Id = Guid.NewGuid(),
            Name = name ?? $"Kategoria testowa {Guid.NewGuid():N}"[..28],
            DisplayOrder = displayOrder,
            IsPantryStaple = isPantryStaple,
            ImageUrl = imageUrl
        };

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.Categories.Add(category);
        await db.SaveChangesAsync();

        tracker.CategoryIds.Add(category.Id);
        return category;
    }

    public async Task<Product> CreateProductAsync(
        Guid? categoryId = null,
        string? name = null,
        Guid? createdByUserId = null,
        string unit = "szt.",
        int? defaultShelfLifeDays = 14,
        string? imageUrl = null)
    {
        var resolvedCategoryId = categoryId ?? await GetCategoryIdAsync();
        var product = new Product
        {
            Id = Guid.NewGuid(),
            CategoryId = resolvedCategoryId,
            Name = name ?? $"Produkt {Guid.NewGuid():N}"[..24],
            CreatedByUserId = createdByUserId,
            Unit = unit,
            DefaultShelfLifeDays = defaultShelfLifeDays,
            ImageUrl = imageUrl
        };

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.Products.Add(product);
        await db.SaveChangesAsync();

        tracker.ProductIds.Add(product.Id);
        return product;
    }

    public async Task<PantryItem> CreatePantryItemAsync(
        Guid userId,
        Guid productId,
        decimal quantity = 1m,
        StorageLocation location = StorageLocation.Fridge,
        DateOnly? expirationDate = null,
        PantryItemStatus status = PantryItemStatus.Active,
        DateTime? resolvedAt = null,
        DateOnly? purchaseDate = null,
        DateTime? createdAt = null)
    {
        var nowUtc = factory.TimeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(nowUtc);
        var item = new PantryItem
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ProductId = productId,
            Quantity = quantity,
            StorageLocation = location,
            Status = status,
            PurchaseDate = purchaseDate ?? today,
            ExpirationDate = expirationDate ?? today.AddDays(7),
            CreatedAt = createdAt ?? nowUtc,
            ResolvedAt = resolvedAt
        };

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.PantryItems.Add(item);
        await db.SaveChangesAsync();

        tracker.UserIds.Add(userId);
        return item;
    }

    public async Task<Recipe> CreateRecipeAsync(
        Guid? createdByUserId = null,
        string? title = null,
        IReadOnlyList<(Guid ProductId, decimal Quantity, string Unit, bool IsOptional)>? ingredients = null,
        IReadOnlyList<Guid>? dietIds = null,
        string? instructions = "Krok 1\nKrok 2",
        int prepTimeMinutes = 20,
        int servings = 2,
        string? imageUrl = null)
    {
        var recipe = new Recipe
        {
            Id = Guid.NewGuid(),
            Title = title ?? $"Przepis {Guid.NewGuid():N}"[..24],
            Instructions = instructions ?? "Krok 1",
            PrepTimeMinutes = prepTimeMinutes,
            Servings = servings,
            CreatedByUserId = createdByUserId,
            ImageUrl = imageUrl
        };

        if (ingredients is not null)
        {
            foreach (var (productId, quantity, unit, isOptional) in ingredients)
            {
                recipe.Ingredients.Add(new RecipeIngredient
                {
                    Id = Guid.NewGuid(),
                    RecipeId = recipe.Id,
                    ProductId = productId,
                    Quantity = quantity,
                    Unit = unit,
                    IsOptional = isOptional
                });
            }
        }

        if (dietIds is not null)
        {
            foreach (var dietId in dietIds)
            {
                recipe.RecipeDiets.Add(new RecipeDiet
                {
                    RecipeId = recipe.Id,
                    DietId = dietId
                });
            }
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.Recipes.Add(recipe);
        await db.SaveChangesAsync();

        tracker.RecipeIds.Add(recipe.Id);
        return recipe;
    }

    public async Task<ShoppingList> CreateShoppingListAsync(
        Guid userId,
        string? name = null,
        bool isMain = false)
    {
        var list = new ShoppingList
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name ?? (isMain ? "Główna lista zakupów" : $"Lista {Guid.NewGuid():N}"[..18]),
            IsMain = isMain
        };

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.ShoppingLists.Add(list);
        await db.SaveChangesAsync();

        tracker.UserIds.Add(userId);
        tracker.ShoppingListIds.Add(list.Id);
        return list;
    }

    public async Task<ShoppingListItem> CreateShoppingListItemAsync(
        Guid shoppingListId,
        Guid? productId = null,
        string name = "Mleko",
        decimal quantity = 1m,
        string? unit = "szt.",
        bool isBought = false)
    {
        var item = new ShoppingListItem
        {
            Id = Guid.NewGuid(),
            ShoppingListId = shoppingListId,
            ProductId = productId,
            Name = name,
            Quantity = quantity,
            Unit = unit,
            IsBought = isBought
        };

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.ShoppingListItems.Add(item);
        await db.SaveChangesAsync();

        tracker.ShoppingListIds.Add(shoppingListId);
        return item;
    }

    public async Task<Notification> CreateNotificationAsync(
        Guid userId,
        Guid? pantryItemId = null,
        string productName = "Mleko",
        int daysRemaining = 2,
        bool isRead = false,
        DateTime? createdAtUtc = null)
    {
        var nowUtc = factory.TimeProvider.GetUtcNow().UtcDateTime;
        var notification = new Notification
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            PantryItemId = pantryItemId,
            ProductName = productName,
            DaysRemaining = daysRemaining,
            IsRead = isRead,
            CreatedAtUtc = createdAtUtc ?? nowUtc
        };

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.Notifications.Add(notification);
        await db.SaveChangesAsync();

        tracker.UserIds.Add(userId);
        return notification;
    }

    public async Task<DevicePushSubscription> CreatePushSubscriptionAsync(
        Guid userId,
        string? endpoint = null,
        string p256dh = "p256dh-key",
        string auth = "auth-secret")
    {
        var sub = new DevicePushSubscription
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Endpoint = endpoint ?? $"https://push.granary.test/sub/{Guid.NewGuid():N}",
            P256dh = p256dh,
            Auth = auth
        };

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.DevicePushSubscriptions.Add(sub);
        await db.SaveChangesAsync();

        tracker.UserIds.Add(userId);
        return sub;
    }

    public async Task<Language> CreateLanguageAsync(
        string code,
        string name,
        bool isActive = true,
        bool isDefault = false,
        int displayOrder = 99)
    {
        var language = new Language
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = name,
            FlagEmoji = string.Empty,
            IsActive = isActive,
            IsDefault = isDefault,
            DisplayOrder = displayOrder
        };

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.Languages.Add(language);
        await db.SaveChangesAsync();

        tracker.LanguageIds.Add(language.Id);
        return language;
    }

    public async Task<SeededRefreshToken> CreateRefreshTokenAsync(
        Guid userId,
        string? token = null,
        DateTime? expiryDate = null,
        bool isRevoked = false)
    {
        var nowUtc = factory.TimeProvider.GetUtcNow().UtcDateTime;
        var rawToken = token ?? Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        var refreshToken = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Token = AuthService.ComputeRefreshTokenHash(rawToken),
            CreationDate = nowUtc,
            ExpiryDate = expiryDate ?? nowUtc.AddDays(7),
            IsRevoked = isRevoked
        };

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.RefreshTokens.Add(refreshToken);
        await db.SaveChangesAsync();

        tracker.UserIds.Add(userId);
        return new SeededRefreshToken(refreshToken, rawToken);
    }

    public async Task AddProductTranslationAsync(Guid productId, Guid languageId, string name, string unit = "pcs")
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.ProductTranslations.Add(new ProductTranslation
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            LanguageId = languageId,
            Name = name,
            Unit = unit
        });
        await db.SaveChangesAsync();
        tracker.ProductIds.Add(productId);
    }

    public async Task AddRecipeTranslationAsync(Guid recipeId, Guid languageId, string title, string instructions = "Step 1")
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.RecipeTranslations.Add(new RecipeTranslation
        {
            Id = Guid.NewGuid(),
            RecipeId = recipeId,
            LanguageId = languageId,
            Title = title,
            Instructions = instructions
        });
        await db.SaveChangesAsync();
        tracker.RecipeIds.Add(recipeId);
    }

    public async Task AddCategoryTranslationAsync(Guid categoryId, Guid languageId, string name)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.CategoryTranslations.Add(new CategoryTranslation
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId,
            LanguageId = languageId,
            Name = name
        });
        await db.SaveChangesAsync();
        tracker.CategoryTranslations.Add((categoryId, languageId));
    }

    public async Task AddDietTranslationAsync(Guid dietId, Guid languageId, string name)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.DietTranslations.Add(new DietTranslation
        {
            DietId = dietId,
            LanguageId = languageId,
            Name = name
        });
        await db.SaveChangesAsync();
        tracker.DietTranslations.Add((dietId, languageId));
    }

    public async Task AddRecipeInteractionAsync(
        Guid userId,
        Guid recipeId,
        bool isFavorite = false,
        bool? vote = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        db.UserRecipeInteractions.Add(new UserRecipeInteraction
        {
            UserId = userId,
            RecipeId = recipeId,
            IsFavorite = isFavorite,
            Vote = vote,
            UpdatedAt = factory.TimeProvider.GetUtcNow().UtcDateTime
        });
        await db.SaveChangesAsync();
        tracker.UserIds.Add(userId);
    }
}
