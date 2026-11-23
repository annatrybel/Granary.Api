using System.Text.Json;
using System.Text.Json.Serialization;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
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

            var existingProducts = await _context.Products.ToListAsync();
            var existingMap = existingProducts.ToDictionary(p => p.Name.Trim(), p => p, StringComparer.OrdinalIgnoreCase);

            var toAdd = new List<Product>();

            foreach (var item in productSeedList)
            {
                var trimmedName = (item.Name ?? string.Empty).Trim();

                var catId = defaultCategoryId;
                if (!string.IsNullOrEmpty(item.CategorySlug) &&
                    slugToCategoryName.TryGetValue(item.CategorySlug, out var targetCatName) &&
                    catByName.TryGetValue(targetCatName.Trim(), out var foundId))
                {
                    catId = foundId;
                }

                if (!existingMap.ContainsKey(trimmedName))
                {
                    toAdd.Add(new Product
                    {
                        Id = Guid.NewGuid(),
                        Name = trimmedName,
                        CategoryId = catId,
                        ImageUrl = item.ImageUrl,
                        Unit = item.DefaultUnit ?? "szt.",
                        DefaultShelfLifeDays = item.DefaultShelfLifeDays > 0 ? item.DefaultShelfLifeDays : 7
                    });
                }
            }

            if (toAdd.Count > 0)
            {
                await _context.Products.AddRangeAsync(toAdd);
                await _context.SaveChangesAsync();
                _logger.LogInformation("ProductSeeder: Pomyślnie dodano {Added} produktów.", toAdd.Count);
            }
        }

        [method: JsonConstructor]
        private sealed record ProductJsonModel(
            string? Name,
            string? CategorySlug,
            string? ImageUrl,
            string? DefaultUnit,
            int DefaultShelfLifeDays);
    }
}
