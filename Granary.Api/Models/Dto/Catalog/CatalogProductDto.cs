namespace Granary.Api.Models.Dto
{
    public class CatalogProductDto
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? LocalizedName { get; set; }
        public string? ImageUrl { get; set; }
        public string? DefaultUnit { get; set; }
        public int DefaultShelfLifeDays { get; set; }
        public Guid CategoryId { get; set; }
        public string CategoryName { get; set; } = string.Empty;
        public string? LocalizedCategoryName { get; set; }
        public string? CategoryImageUrl { get; set; }
        public Guid? CreatedByUserId { get; set; }
        public Dictionary<string, string>? Translations { get; set; }
    }
}