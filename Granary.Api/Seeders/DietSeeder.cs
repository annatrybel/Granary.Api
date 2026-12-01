using System.Text.Json;
using System.Text.Json.Serialization;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Seeders
{
    public class DietSeeder
    {
        private static readonly JsonSerializerOptions CaseInsensitiveJsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly GranaryDbContext _context;
        private readonly ILogger<DietSeeder> _logger;

        public DietSeeder(GranaryDbContext context, ILogger<DietSeeder> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task SeedAsync()
        {
            var filePath = Path.Combine(AppContext.BaseDirectory, "Seeders", "Data", "diets.json");

            if (!File.Exists(filePath))
            {
                filePath = Path.Combine(Directory.GetCurrentDirectory(), "Seeders", "Data", "diets.json");
            }

            if (!File.Exists(filePath))
            {
                _logger.LogWarning("Plik diets.json nie został znaleziony pod ścieżką: {Path}", filePath);
                return;
            }

            try
            {
                var json = await File.ReadAllTextAsync(filePath);
                var seedModels = JsonSerializer.Deserialize<List<DietJsonModel>>(json, CaseInsensitiveJsonOptions);
                if (seedModels is not { Count: > 0 }) return;

                var existingDiets = await _context.Diets.ToListAsync();
                var byCode = existingDiets.ToDictionary(d => d.Code.Trim(), d => d, StringComparer.OrdinalIgnoreCase);

                if (existingDiets.Count == 0)
                {
                    var toAdd = new List<Diet>();
                    foreach (var item in seedModels)
                    {
                        var diet = new Diet
                        {
                            Id = item.Id != Guid.Empty ? item.Id : Guid.NewGuid(),
                            Code = item.Code.Trim(),
                            Name = item.Name.Trim(),
                            DisplayOrder = item.DisplayOrder
                        };
                        toAdd.Add(diet);
                        byCode[diet.Code] = diet;
                    }

                    await _context.Diets.AddRangeAsync(toAdd);
                    await _context.SaveChangesAsync();
                    _logger.LogInformation("Pomyślnie zasiano {Count} diet do bazy.", toAdd.Count);
                }

                var languagesByCode = await _context.Languages
                    .AsNoTracking()
                    .ToDictionaryAsync(l => l.Code.Trim().ToLowerInvariant(), l => l.Id);

                if (languagesByCode.Count == 0) return;

                var existingTranslations = (await _context.DietTranslations
                    .AsNoTracking()
                    .Select(t => new { t.DietId, t.LanguageId })
                    .ToListAsync())
                    .Select(x => (x.DietId, x.LanguageId))
                    .ToHashSet();

                var addedTranslations = 0;
                foreach (var item in seedModels)
                {
                    if (item.Translations is not { Count: > 0 }) continue;
                    if (!byCode.TryGetValue(item.Code.Trim(), out var diet)) continue;

                    foreach (var (langCode, translatedName) in item.Translations)
                    {
                        if (string.IsNullOrWhiteSpace(translatedName)) continue;
                        if (!languagesByCode.TryGetValue(langCode.Trim().ToLowerInvariant(), out var langId)) continue;
                        if (!existingTranslations.Add((diet.Id, langId))) continue;

                        _context.DietTranslations.Add(new DietTranslation
                        {
                            DietId = diet.Id,
                            LanguageId = langId,
                            Name = translatedName.Trim()
                        });
                        addedTranslations++;
                    }
                }

                if (addedTranslations > 0)
                {
                    await _context.SaveChangesAsync();
                    _logger.LogInformation("DietSeeder: Załadowano {Count} tłumaczeń diet.", addedTranslations);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Wystąpił błąd podczas seedowania diet.");
            }
        }

        [method: JsonConstructor]
        private sealed record DietJsonModel(
            Guid Id,
            string Code,
            string Name,
            int DisplayOrder,
            Dictionary<string, string>? Translations);
    }
}
