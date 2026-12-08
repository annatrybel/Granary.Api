using System.Text.Json;
using System.Text.Json.Serialization;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Services.Catalog;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Seeders
{
    public class ProductSeeder
    {
        private static readonly JsonSerializerOptions CaseInsensitiveJsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly GranaryDbContext _context;
        private readonly ILogger<ProductSeeder> _logger;

        public ProductSeeder(GranaryDbContext context, ILogger<ProductSeeder> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task SeedAsync()
        {
            var categories = await _context.Categories.ToListAsync();
            if (categories.Count == 0)
            {
                _logger.LogWarning("Brak kategorii w bazie. Najpierw uruchom CategorySeeder!");
                return;
            }

            var slugToCategoryName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["dairy"] = "Nabiał i Jaja",
                ["bakery"] = "Pieczywo",
                ["fruits"] = "Owoce i Warzywa",
                ["vegetables"] = "Owoce i Warzywa",
                ["meat"] = "Mięso i Wędliny",
                ["fish"] = "Ryby i Owoce morza",
                ["pantry"] = "Spiżarnia i Suche",
                ["sauces"] = "Sosy i Dodatki",
                ["spices"] = "Przyprawy i Zioła",
                ["beverages"] = "Napoje",
                ["snacks"] = "Przekąski",
                ["frozen"] = "Mrożonki"
            };

            var catByName = categories.ToDictionary(c => c.Name.Trim(), c => c.Id, StringComparer.OrdinalIgnoreCase);
            var defaultCategoryId = categories.FirstOrDefault(c => string.Equals(c.Name, "inne", StringComparison.OrdinalIgnoreCase))?.Id
                                    ?? categories[0].Id;

            var jsonPath = Path.Combine(AppContext.BaseDirectory, "Seeders", "Data", "products.json");
            if (!File.Exists(jsonPath))
            {
                jsonPath = Path.Combine(Directory.GetCurrentDirectory(), "Seeders", "Data", "products.json");
            }

            if (!File.Exists(jsonPath))
            {
                _logger.LogWarning("Nie znaleziono pliku products.json pod ścieżką: {Path}", jsonPath);
                return;
            }

            var jsonContent = await File.ReadAllTextAsync(jsonPath);
            var productSeedList = JsonSerializer.Deserialize<List<ProductJsonModel>>(jsonContent, CaseInsensitiveJsonOptions);

            if (productSeedList is not { Count: > 0 }) return;

            var existingProducts = await _context.Products
                .Where(p => p.CreatedByUserId == null)
                .ToListAsync();
            var existingMap = existingProducts
                .GroupBy(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var toAdd = new List<Product>();

            foreach (var item in productSeedList)
            {
                var trimmedName = (item.Name ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(trimmedName)) continue;

                var catId = defaultCategoryId;
                if (!string.IsNullOrEmpty(item.CategorySlug) &&
                    slugToCategoryName.TryGetValue(item.CategorySlug, out var targetCatName) &&
                    catByName.TryGetValue(targetCatName.Trim(), out var foundId))
                {
                    catId = foundId;
                }

                if (!existingMap.ContainsKey(trimmedName))
                {
                    var product = new Product
                    {
                        Id = Guid.NewGuid(),
                        Name = trimmedName,
                        CategoryId = catId,
                        ImageUrl = item.ImageUrl,
                        Unit = UnitNormalization.NormalizeCanonical(item.DefaultUnit),
                        DefaultShelfLifeDays = item.DefaultShelfLifeDays > 0 ? item.DefaultShelfLifeDays : 7
                    };
                    toAdd.Add(product);
                    existingMap[trimmedName] = product;
                }
            }

            if (toAdd.Count > 0)
            {
                await _context.Products.AddRangeAsync(toAdd);
                await _context.SaveChangesAsync();
                _logger.LogInformation("ProductSeeder: Pomyślnie dodano {Added} produktów.", toAdd.Count);
            }

            var languagesByCode = await _context.Languages
                .AsNoTracking()
                .ToDictionaryAsync(l => l.Code.Trim().ToLowerInvariant(), l => l.Id);

            if (languagesByCode.Count == 0) return;

            var existingTranslations = (await _context.ProductTranslations
                .AsNoTracking()
                .Select(t => new { t.ProductId, t.LanguageId })
                .ToListAsync())
                .Select(x => (x.ProductId, x.LanguageId))
                .ToHashSet();

            var addedTranslations = 0;
            foreach (var item in productSeedList)
            {
                if (item.Translations is not { Count: > 0 }) continue;
                var trimmedName = (item.Name ?? string.Empty).Trim();
                if (!existingMap.TryGetValue(trimmedName, out var product)) continue;

                foreach (var (langCode, translatedName) in item.Translations)
                {
                    if (string.IsNullOrWhiteSpace(translatedName)) continue;
                    if (!languagesByCode.TryGetValue(langCode.Trim().ToLowerInvariant(), out var langId)) continue;
                    if (!existingTranslations.Add((product.Id, langId))) continue;

                    var trimmed = translatedName.Trim();
                    _context.ProductTranslations.Add(new ProductTranslation
                    {
                        Id = Guid.NewGuid(),
                        ProductId = product.Id,
                        LanguageId = langId,
                        Name = trimmed.Length > 200 ? trimmed[..200] : trimmed
                    });
                    addedTranslations++;
                }
            }

            if (addedTranslations > 0)
            {
                await _context.SaveChangesAsync();
                _logger.LogInformation("ProductSeeder: Załadowano {Count} tłumaczeń produktów.", addedTranslations);
            }
        }

        [method: JsonConstructor]
        private sealed record ProductJsonModel(
            string? Name,
            string? CategorySlug,
            string? ImageUrl,
            string? DefaultUnit,
            int DefaultShelfLifeDays,
            Dictionary<string, string>? Translations);
    }
}
