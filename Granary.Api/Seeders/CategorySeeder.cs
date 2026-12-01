using System.Text.Json;
using System.Text.Json.Serialization;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Seeders
{
    public class CategorySeeder
    {
        private static readonly JsonSerializerOptions CaseInsensitiveJsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly GranaryDbContext _context;
        private readonly ILogger<CategorySeeder> _logger;

        public CategorySeeder(GranaryDbContext context, ILogger<CategorySeeder> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task SeedAsync()
        {
            var jsonPath = Path.Combine(AppContext.BaseDirectory, "Seeders", "Data", "categories.json");
            if (!File.Exists(jsonPath))
            {
                jsonPath = Path.Combine(Directory.GetCurrentDirectory(), "Seeders", "Data", "categories.json");
            }
            if (!File.Exists(jsonPath))
            {
                _logger.LogWarning("Nie znaleziono pliku categories.json pod ścieżką: {Path}", jsonPath);
                return;
            }

            var jsonContent = await File.ReadAllTextAsync(jsonPath);
            var seedModels = JsonSerializer.Deserialize<List<CategoryJsonModel>>(jsonContent, CaseInsensitiveJsonOptions);
            if (seedModels is not { Count: > 0 }) return;

            var existingCategories = await _context.Categories.ToListAsync();
            var byName = existingCategories.ToDictionary(c => c.Name.Trim(), c => c, StringComparer.OrdinalIgnoreCase);

            var addedCategories = 0;
            if (existingCategories.Count == 0)
            {
                foreach (var item in seedModels)
                {
                    var name = (item.Name ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(name) || byName.ContainsKey(name)) continue;

                    var category = new Category
                    {
                        Id = Guid.NewGuid(),
                        Name = name,
                        ImageUrl = item.ImageUrl,
                        DisplayOrder = item.DisplayOrder,
                        IsPantryStaple = item.IsPantryStaple
                    };
                    _context.Categories.Add(category);
                    byName[name] = category;
                    addedCategories++;
                }

                if (addedCategories > 0)
                {
                    await _context.SaveChangesAsync();
                    _logger.LogInformation("CategorySeeder: Pomyślnie załadowano {Count} kategorii.", addedCategories);
                }
            }

            var languagesByCode = await _context.Languages
                .AsNoTracking()
                .ToDictionaryAsync(l => l.Code.Trim().ToLowerInvariant(), l => l.Id);

            if (languagesByCode.Count == 0) return;

            var existingTranslations = (await _context.CategoryTranslations
                .AsNoTracking()
                .Select(t => new { t.CategoryId, t.LanguageId })
                .ToListAsync())
                .Select(x => (x.CategoryId, x.LanguageId))
                .ToHashSet();

            var addedTranslations = 0;
            foreach (var item in seedModels)
            {
                if (item.Translations is not { Count: > 0 }) continue;
                var name = (item.Name ?? string.Empty).Trim();
                if (!byName.TryGetValue(name, out var category)) continue;

                foreach (var (langCode, translatedName) in item.Translations)
                {
                    if (string.IsNullOrWhiteSpace(translatedName)) continue;
                    if (!languagesByCode.TryGetValue(langCode.Trim().ToLowerInvariant(), out var langId)) continue;
                    if (!existingTranslations.Add((category.Id, langId))) continue;

                    var trimmed = translatedName.Trim();
                    _context.CategoryTranslations.Add(new CategoryTranslation
                    {
                        Id = Guid.NewGuid(),
                        CategoryId = category.Id,
                        LanguageId = langId,
                        Name = trimmed.Length > 100 ? trimmed[..100] : trimmed
                    });
                    addedTranslations++;
                }
            }

            if (addedTranslations > 0)
            {
                await _context.SaveChangesAsync();
                _logger.LogInformation("CategorySeeder: Załadowano {Count} tłumaczeń kategorii.", addedTranslations);
            }
        }

        [method: JsonConstructor]
        private sealed record CategoryJsonModel(
            string? Name,
            string? ImageUrl,
            int DisplayOrder,
            bool IsPantryStaple,
            Dictionary<string, string>? Translations);
    }
}
