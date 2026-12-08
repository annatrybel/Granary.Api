using System.Text.Json;
using System.Text.Json.Serialization;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Services.Catalog;
using Microsoft.EntityFrameworkCore;

using RecipeEntity = Granary.Api.Models.DatabaseModels.Recipe;

namespace Granary.Api.Seeders
{
    public class RecipeSeeder
    {
        private static readonly JsonSerializerOptions CaseInsensitiveJsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly GranaryDbContext _context;
        private readonly ILogger<RecipeSeeder> _logger;

        public RecipeSeeder(GranaryDbContext context, ILogger<RecipeSeeder> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task SeedAsync()
        {
            var jsonPath = Path.Combine(AppContext.BaseDirectory, "Seeders", "Data", "recipes.json");
            if (!File.Exists(jsonPath))
            {
                jsonPath = Path.Combine(Directory.GetCurrentDirectory(), "Seeders", "Data", "recipes.json");
            }

            if (!File.Exists(jsonPath))
            {
                _logger.LogWarning("Nie znaleziono pliku recipes.json pod ścieżką: {Path}", jsonPath);
                return;
            }

            var jsonContent = await File.ReadAllTextAsync(jsonPath);
            var seedModels = JsonSerializer.Deserialize<List<RecipeJsonModel>>(jsonContent, CaseInsensitiveJsonOptions);

            if (seedModels is not { Count: > 0 }) return;

            var existingRecipes = await _context.Recipes
                .AsNoTracking()
                .Where(r => r.CreatedByUserId == null)
                .ToListAsync();
            var existingRecipeMap = existingRecipes
                .GroupBy(r => r.Title.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

            if (existingRecipes.Count == 0)
            {
                var existingProducts = await _context.Products.ToListAsync();
#pragma warning disable CA1304, CA1311, CA1862 // Translated to PostgreSQL LOWER() by EF Core
                var defaultCategory = await _context.Categories.FirstOrDefaultAsync(c => c.Name.ToLower() == "inne")
#pragma warning restore CA1304, CA1311, CA1862
                                      ?? await _context.Categories.FirstOrDefaultAsync();
                var defaultCategoryId = defaultCategory?.Id ?? Guid.NewGuid();

                var recipesWithIngredients = await _context.RecipeIngredients
                    .AsNoTracking()
                    .Select(ri => ri.RecipeId)
                    .Distinct()
                    .ToHashSetAsync();

                foreach (var rModel in seedModels)
                {
                    var trimmedTitle = rModel.Title.Trim();

                    if (!existingRecipeMap.TryGetValue(trimmedTitle, out var recipeId))
                    {
                        recipeId = Guid.NewGuid();
                        var newRecipe = new RecipeEntity
                        {
                            Id = recipeId,
                            Title = trimmedTitle,
                            Instructions = rModel.Instructions ?? string.Empty,
                            PrepTimeMinutes = rModel.PrepTimeMinutes > 0 ? rModel.PrepTimeMinutes : 15,
                            Servings = rModel.Servings > 0 ? rModel.Servings : 2,
                            ImageUrl = rModel.ImageUrl,
                            CreatedAt = DateTime.UtcNow,
                            CreatedByUserId = null
                        };

                        _context.Recipes.Add(newRecipe);
                        existingRecipeMap[trimmedTitle] = recipeId;
                    }

                    if (recipesWithIngredients.Contains(recipeId))
                    {
                        continue;
                    }

                    foreach (var ingModel in rModel.Ingredients ?? [])
                    {
                        var trimmedIngName = (ingModel.ProductName ?? string.Empty).Trim();
                        var resolvedUnit = UnitNormalization.NormalizeCanonical(ingModel.Unit);

                        var product = existingProducts.FirstOrDefault(p =>
                            string.Equals(p.Name.Trim(), trimmedIngName, StringComparison.OrdinalIgnoreCase));

                        if (product == null)
                        {
                            product = existingProducts.FirstOrDefault(p =>
                                p.Name.Contains(trimmedIngName, StringComparison.OrdinalIgnoreCase) ||
                                trimmedIngName.Contains(p.Name, StringComparison.OrdinalIgnoreCase));
                        }

                        if (product == null)
                        {
                            product = new Product
                            {
                                Id = Guid.NewGuid(),
                                Name = trimmedIngName,
                                CategoryId = defaultCategoryId,
                                Unit = resolvedUnit,
                                CreatedByUserId = null,
                                CreatedAt = DateTime.UtcNow
                            };

                            _context.Products.Add(product);
                            existingProducts.Add(product);
                        }

                        _context.RecipeIngredients.Add(new RecipeIngredient
                        {
                            Id = Guid.NewGuid(),
                            RecipeId = recipeId,
                            ProductId = product.Id,
                            Quantity = ingModel.Quantity > 0 ? ingModel.Quantity : 1,
                            Unit = resolvedUnit,
                            IsOptional = ingModel.IsOptional
                        });
                    }

                    recipesWithIngredients.Add(recipeId);
                }

                await _context.SaveChangesAsync();
                _logger.LogInformation("RecipeSeeder: Pomyślnie załadowano przepisy globalne ze spójnymi jednostkami.");
            }

            var languagesByCode = await _context.Languages
                .AsNoTracking()
                .ToDictionaryAsync(l => l.Code.Trim().ToLowerInvariant(), l => l.Id);

            if (languagesByCode.Count == 0) return;

            var existingTranslations = (await _context.RecipeTranslations
                .AsNoTracking()
                .Select(t => new { t.RecipeId, t.LanguageId })
                .ToListAsync())
                .Select(x => (x.RecipeId, x.LanguageId))
                .ToHashSet();

            var addedTranslations = 0;
            foreach (var rModel in seedModels)
            {
                if (rModel.Translations is not { Count: > 0 }) continue;
                var trimmedTitle = rModel.Title.Trim();
                if (!existingRecipeMap.TryGetValue(trimmedTitle, out var recipeId)) continue;

                foreach (var (langCode, translation) in rModel.Translations)
                {
                    if (translation is null || string.IsNullOrWhiteSpace(translation.Title)) continue;
                    if (!languagesByCode.TryGetValue(langCode.Trim().ToLowerInvariant(), out var langId)) continue;
                    if (!existingTranslations.Add((recipeId, langId))) continue;

                    var trimmedEnTitle = translation.Title.Trim();
                    _context.RecipeTranslations.Add(new RecipeTranslation
                    {
                        Id = Guid.NewGuid(),
                        RecipeId = recipeId,
                        LanguageId = langId,
                        Title = trimmedEnTitle.Length > 200 ? trimmedEnTitle[..200] : trimmedEnTitle,
                        Instructions = translation.Instructions ?? string.Empty
                    });
                    addedTranslations++;
                }
            }

            if (addedTranslations > 0)
            {
                await _context.SaveChangesAsync();
                _logger.LogInformation("RecipeSeeder: Załadowano {Count} tłumaczeń przepisów.", addedTranslations);
            }
        }

        [method: JsonConstructor]
        private sealed record RecipeJsonModel(
            string Title,
            string? Instructions,
            int PrepTimeMinutes,
            int Servings,
            string? ImageUrl,
            IReadOnlyList<IngredientJsonModel>? Ingredients,
            Dictionary<string, RecipeTranslationJsonModel>? Translations);

        [method: JsonConstructor]
        private sealed record RecipeTranslationJsonModel(
            string Title,
            string? Instructions);

        [method: JsonConstructor]
        private sealed record IngredientJsonModel(
            string? ProductName,
            decimal Quantity,
            string? Unit,
            bool IsOptional);
    }
}
