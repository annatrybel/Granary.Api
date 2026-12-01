namespace Granary.Api.Models.Dto.Catalog;

public class ScannedProductDto
{
    public Guid? MatchedProductId { get; set; }
    public Guid? CategoryId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string DefaultUnit { get; set; } = "pcs";
    public int EstimatedExpiryDays { get; set; } = 7;
    public string SuggestedLocation { get; set; } = "Fridge";
    public string? ImageUrl { get; set; }
}