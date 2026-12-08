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
        var aliasKey = cleaned.Replace(".", string.Empty, StringComparison.Ordinal);

        return aliasKey switch
        {
            "szt" or "sztuka" or "sztuki" or "sztuk" or "pc" or "pcs" or "piece" or "pieces" => "pcs",
            "op" or "opak" or "opakowanie" or "opakowania" or "pkg" or "pack" or "packs" or "package" or "packages" => "pkg",
            "g" or "gr" or "gram" or "gramy" or "grams" => "g",
            "kg" or "kilogram" or "kilograms" => "kg",
            "ml" or "mililitr" or "milliliter" or "milliliters" or "millilitre" or "millilitres" => "ml",
            "l" or "litr" or "litry" or "liter" or "liters" or "litre" or "litres" => "l",
            "łyżka" or "lyzka" or "tbsp" => "tbsp",
            "łyżeczka" or "lyzeczka" or "tsp" => "tsp",
            "szklanka" or "cup" => "cup",
            "szczypta" or "pinch" => "pinch",
            _ => cleaned
        };
    }

    public static string NormalizeStrictCanonical(string? unit, string fallback = DefaultCanonicalUnit)
    {
        var normalized = NormalizeCanonical(unit, fallback);
        return normalized is "pcs" or "pkg" or "g" or "kg" or "ml" or "l"
            ? normalized
            : fallback;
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
