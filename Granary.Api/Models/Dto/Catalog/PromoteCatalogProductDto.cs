namespace Granary.Api.Models.Dto.Catalog
{
    public class PromoteCatalogProductDto
    {
        public string? Name { get; set; }
        public string? ImageUrl { get; set; }
        public string? DefaultUnit { get; set; }
        public int? DefaultShelfLifeDays { get; set; }
        public Guid? CategoryId { get; set; }
        public Dictionary<string, string?>? Translations { get; set; }
    }
}
