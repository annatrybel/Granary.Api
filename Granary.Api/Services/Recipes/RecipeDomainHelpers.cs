using System.Globalization;
using System.Text.RegularExpressions;
using Granary.Api.Extensions;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto.Recipes;
using Granary.Api.Services.Catalog;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Storage;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Recipes;

internal static partial class RecipeDomainHelpers
{
    internal const int MinimumVotesForNeedsAttention = 3;

    [GeneratedRegex(@"^\d+[\.\)]\s*")]
    private static partial Regex LeadingStepNumberRegex();

    [GeneratedRegex(@"^([0-9]+(?:\.[0-9]+)?)\s*(.*)$")]
    private static partial Regex QuantityAndUnitRegex();

    internal static string FormatInstructions(IEnumerable<string>? steps, string fallback = "Brak szczegółowej instrukcji.")
    {
        if (steps == null)
        {
            return fallback;
        }

        var normalized = steps
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .ToList();

        return normalized.Count > 0 ? string.Join("\n", normalized) : fallback;
    }

    internal static List<string> SplitSteps(string instructions) =>
        [.. instructions
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => LeadingStepNumberRegex().Replace(s, string.Empty).Trim())
            .Where(s => s.Length > 0)];

    internal static (decimal Quantity, string Unit) ParseQuantityAndUnit(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return (1m, UnitNormalization.DefaultCanonicalUnit);
        }

        var match = QuantityAndUnitRegex().Match(input.Trim().Replace(',', '.'));

        return match.Success && decimal.TryParse(match.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var qty)
            ? (qty, UnitNormalization.NormalizeCanonical(match.Groups[2].Value))
            : (1m, UnitNormalization.DefaultCanonicalUnit);
    }

    internal static async Task<ServiceError?> ValidateDietIdsAsync(
        GranaryDbContext context,
        IReadOnlyCollection<Guid>? dietIds,
        CancellationToken ct = default)
    {
        if (dietIds is not { Count: > 0 })
        {
            return null;
        }

        var distinctDietIds = dietIds.Distinct().ToList();
        var existingDietsCount = await context.Diets.CountAsync(d => distinctDietIds.Contains(d.Id), ct);

        return existingDietsCount == distinctDietIds.Count
            ? null
            : ServiceError.NotFound("Diet.NotFound", "Jedna z wybranych diet nie istnieje w słowniku.");
    }

    internal static List<RecipeDiet> BuildRecipeDiets(Guid recipeId, IReadOnlyCollection<Guid>? dietIds) =>
        dietIds is { Count: > 0 }
            ? dietIds.Distinct().Select(dietId => new RecipeDiet
            {
                RecipeId = recipeId,
                DietId = dietId
            }).ToList()
            : [];

    internal static async Task DeleteRecipeCascadeAsync(
        GranaryDbContext context,
        IFileStorageService fileStorageService,
        Recipe recipe,
        CancellationToken ct = default)
    {
        var imageUrl = recipe.ImageUrl;
        var interactions = await context.UserRecipeInteractions
            .Where(x => x.RecipeId == recipe.Id)
            .ToListAsync(ct);

        context.UserRecipeInteractions.RemoveRange(interactions);
        context.RecipeTranslations.RemoveRange(recipe.Translations);
        context.RecipeIngredients.RemoveRange(recipe.Ingredients);
        context.RecipeDiets.RemoveRange(recipe.RecipeDiets);
        context.Recipes.Remove(recipe);

        await context.SaveChangesAsync(ct);
        await fileStorageService.DeleteFileAsync(imageUrl, ct);
    }

    internal static async Task<List<DietDto>> GetLocalizedDietsAsync(
        GranaryDbContext context,
        ILocalizationService localizationService,
        string lang = "pl",
        CancellationToken ct = default)
    {
        var targetLangId = (await localizationService.ResolveLanguageAsync(lang, ct)).Id;

        return await context.Diets
            .AsNoTracking()
            .OrderBy(d => d.DisplayOrder)
            .Select(d => new DietDto
            {
                Id = d.Id,
                Code = d.Code,
                Name = d.Translations
                    .Where(t => t.LanguageId == targetLangId)
                    .Select(t => t.Name)
                    .FirstOrDefault() ?? d.Name
            })
            .ToListAsync(ct);
    }

    internal static IQueryable<Recipe> WhereMatchesSearch(this IQueryable<Recipe> query, string? rawSearch)
    {
        if (string.IsNullOrWhiteSpace(rawSearch))
        {
            return query;
        }

        var pattern = rawSearch.Trim().ToContainsPattern();
        return query.Where(r =>
            EF.Functions.ILike(r.Title, pattern, "\\") ||
            r.Translations.Any(t => EF.Functions.ILike(t.Title, pattern, "\\")) ||
            r.Ingredients.Any(i =>
                EF.Functions.ILike(i.Product.Name, pattern, "\\") ||
                i.Product.Translations.Any(pt => EF.Functions.ILike(pt.Name, pattern, "\\"))));
    }

    internal static IQueryable<Recipe> WhereNeedsAttention(this IQueryable<Recipe> query, GranaryDbContext context) =>
        query.Where(r =>
            r.CreatedByUserId == null &&
            context.UserRecipeInteractions.Count(x => x.RecipeId == r.Id && x.Vote != null) >= MinimumVotesForNeedsAttention &&
            context.UserRecipeInteractions.Count(x => x.RecipeId == r.Id && x.Vote == false) >
            context.UserRecipeInteractions.Count(x => x.RecipeId == r.Id && x.Vote == true));

    internal static bool IsNeedsAttention(int likesCount, int dislikesCount) =>
        likesCount + dislikesCount >= MinimumVotesForNeedsAttention && dislikesCount > likesCount;
}
