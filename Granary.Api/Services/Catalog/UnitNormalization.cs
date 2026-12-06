namespace Granary.Api.Services.Catalog;

public static class UnitNormalization
{
    public const string DefaultCanonicalUnit = "pcs";

    public static string NormalizeCanonical(string? unit, string fallback = DefaultCanonicalUnit)
    {
        if (string.IsNullOrWhiteSpace(unit))
        {
            return fallback;
        }

        var cleaned = unit.Trim().ToLowerInvariant();
        return cleaned switch
        {
            "szt" or "szt." or "sztuka" or "sztuki" or "sztuk" or "pc" or "pcs" or "piece" or "pieces" => "pcs",
            "g" or "gr" or "gram" or "grams" => "g",
            "kg" or "kilogram" or "kilograms" => "kg",
            "ml" or "milliliter" or "milliliters" or "millilitre" or "millilitres" => "ml",
            "l" or "litr" or "litry" or "liter" or "liters" or "litre" or "litres" => "l",
            "opak" or "opak." or "opakowanie" or "opakowania" or "pkg" or "pack" or "packs" or "package" or "packages" => "pkg",
            _ => cleaned
        };
    }

    public static decimal ConvertQuantity(decimal quantity, string? fromUnit, string? toUnit)
    {
        if (string.IsNullOrWhiteSpace(fromUnit) || string.IsNullOrWhiteSpace(toUnit))
        {
            return quantity;
        }

        var normalizedFrom = NormalizeCanonical(fromUnit, string.Empty);
        var normalizedTo = NormalizeCanonical(toUnit, string.Empty);

        if (string.Equals(normalizedFrom, normalizedTo, StringComparison.Ordinal))
        {
            return quantity;
        }

        return (normalizedFrom, normalizedTo) switch
        {
            ("kg", "g") => quantity * 1000m,
            ("g", "kg") => quantity / 1000m,
            ("l", "ml") => quantity * 1000m,
            ("ml", "l") => quantity / 1000m,
            _ => quantity
        };
    }
}
