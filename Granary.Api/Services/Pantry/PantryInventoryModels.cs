using Granary.Api.Models.Enums;

namespace Granary.Api.Services.Pantry;

public sealed record PantryStockAdditionItem(
    Guid ProductId,
    decimal Quantity,
    StorageLocation DestinationLocation,
    DateOnly ExpirationDate,
    DateOnly? PurchaseDate = null);

public sealed record PantryIngredientRequirement(
    Guid ProductId,
    decimal RequiredQuantity,
    string LocalizedProductName,
    string Unit);

public static class PantryNormalization
{
    public static decimal NormalizeQuantity(decimal quantity)
        => quantity > 0 ? quantity : 1m;

    public static DateOnly NormalizePurchaseDate(DateOnly? purchaseDate, DateOnly fallbackToday)
        => purchaseDate is { } pd && pd != default ? pd : fallbackToday;
}
