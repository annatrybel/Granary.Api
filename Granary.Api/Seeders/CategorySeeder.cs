using System.Text.Json;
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
            if (await _context.Categories.AnyAsync()) return;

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
            var categories = JsonSerializer.Deserialize<List<Category>>(jsonContent, CaseInsensitiveJsonOptions);

            if (categories is { Count: > 0 })
            {
                await _context.Categories.AddRangeAsync(categories);
                await _context.SaveChangesAsync();
                _logger.LogInformation("CategorySeeder: Pomyślnie załadowano {Count} kategorii.", categories.Count);
            }
        }
    }
}