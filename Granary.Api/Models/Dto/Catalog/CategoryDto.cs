namespace Granary.Api.Models.Dto.Catalog
{
    public class CategoryDto
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? LocalizedName { get; set; }
        public string? ImageUrl { get; set; }
        public int DisplayOrder { get; set; }
        public bool IsPantryStaple { get; set; }
        public Dictionary<string, string>? Translations { get; set; }
    }
}
