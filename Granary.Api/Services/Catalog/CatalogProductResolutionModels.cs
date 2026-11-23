namespace Granary.Api.Services.Catalog;

public sealed record CustomProductResolutionItem(
    string Name,
    Guid? CategoryId = null,
    string? Unit = null,
    string? ImageUrl = null,
    int? DefaultShelfLifeDays = null);

public sealed record ResolvedCatalogProduct(
    Guid ProductId,
    string Name,
    string Unit,
    int DefaultShelfLifeDays,
    bool CreatedNew);

public sealed record UpdateOwnerCustomProductCommand(
    string? Name,
    Guid? CategoryId,
    string? Unit,
    string? ImageUrl);
