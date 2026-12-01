using System.Text.Json;
using System.Text.Json.Serialization;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Seeders
{
    public class LanguageSeeder
    {
        private static readonly JsonSerializerOptions CaseInsensitiveJsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly GranaryDbContext _context;
        private readonly ILogger<LanguageSeeder> _logger;

        public LanguageSeeder(GranaryDbContext context, ILogger<LanguageSeeder> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task SeedAsync()
        {
            try
            {
                if (await _context.Languages.AnyAsync())
                {
                    return;
                }

                var languagesPath = ResolveFilePath("languages.json");
                _logger.LogInformation("Wczytywanie języków ze ścieżki: {Path}", languagesPath);

                var json = await File.ReadAllTextAsync(languagesPath);
                var languagesData = JsonSerializer.Deserialize<List<LanguageSeedModel>>(json, CaseInsensitiveJsonOptions);

                if (languagesData is { Count: > 0 })
                {
                    var languages = languagesData.Select(l => new Language
                    {
                        Id = Guid.NewGuid(),
                        Code = l.Code,
                        Name = l.Name,
                        FlagEmoji = l.FlagEmoji,
                        IsActive = l.IsActive,
                        IsDefault = l.IsDefault,
                        DisplayOrder = l.DisplayOrder
                    }).ToList();

                    await _context.Languages.AddRangeAsync(languages);
                    await _context.SaveChangesAsync();
                    _logger.LogInformation("Pomyślnie zaseedowano {Count} języków.", languages.Count);
                }
            }
            catch (Exception ex)
            {
                _logger.LogCritical(ex, "Krytyczny błąd podczas seedowania języków.");
                throw;
            }
        }

        private static string ResolveFilePath(string fileName)
        {
            var basePath = Path.Combine(AppContext.BaseDirectory, "Seeders", "Data", fileName);
            if (File.Exists(basePath)) return basePath;

            var currentPath = Path.Combine(Directory.GetCurrentDirectory(), "Seeders", "Data", fileName);
            return File.Exists(currentPath) ? currentPath : throw new FileNotFoundException($"Nie odnaleziono pliku: {fileName}. Szukano w: {basePath} oraz {currentPath}");
        }

        [method: JsonConstructor]
        private sealed record LanguageSeedModel(string Code, string Name, string FlagEmoji, bool IsActive, bool IsDefault, int DisplayOrder);
    }
}