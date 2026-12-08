namespace Granary.Api.Services.Localization;

public sealed record BackendResourcePack(
    string LanguageCode,
    string ExpiryPushTitle,
    string ExpiryPushTodayFormat,
    string ExpiryPushTomorrowFormat,
    string ExpiryPushInDaysFormat,
    string EmailAccountActivationSubject,
    string EmailPasswordResetSubject,
    string EmailAccountSetupSubject,
    string EmailChangeConfirmationSubject,
    string EmailSharedPantryInvitationSubjectFormat,
    string EmailContactConfirmationSubject,
    string DefaultInviterName,
    string DefaultUserGreeting,
    string FallbackProductName,
    string FallbackCategoryName);

public static class BackendResources
{
    public const string DefaultLanguageCode = "pl";

    private static readonly Dictionary<string, BackendResourcePack> Packs =
        new Dictionary<string, BackendResourcePack>(StringComparer.OrdinalIgnoreCase)
        {
            ["pl"] = new BackendResourcePack(
                LanguageCode: "pl",
                ExpiryPushTitle: "Granary: Ważność produktu!",
                ExpiryPushTodayFormat: "{0} traci ważność dzisiaj!",
                ExpiryPushTomorrowFormat: "{0} traci ważność jutro!",
                ExpiryPushInDaysFormat: "{0} traci ważność za {1} dni",
                EmailAccountActivationSubject: "Aktywuj swoje konto – Granary",
                EmailPasswordResetSubject: "Reset hasła – Granary",
                EmailAccountSetupSubject: "Granary - ustaw hasło do swojego konta",
                EmailChangeConfirmationSubject: "Potwierdź zmianę adresu e-mail – Granary",
                EmailSharedPantryInvitationSubjectFormat: "{0} zaprasza Cię do wspólnej spiżarni '{1}'!",
                EmailContactConfirmationSubject: "Potwierdzenie otrzymania wiadomości – Granary",
                DefaultInviterName: "Współdomownik",
                DefaultUserGreeting: "Użytkowniku",
                FallbackProductName: "Produkt",
                FallbackCategoryName: "Inne"),

            ["en"] = new BackendResourcePack(
                LanguageCode: "en",
                ExpiryPushTitle: "Granary: Product expiring soon!",
                ExpiryPushTodayFormat: "{0} expires today!",
                ExpiryPushTomorrowFormat: "{0} expires tomorrow!",
                ExpiryPushInDaysFormat: "{0} expires in {1} days",
                EmailAccountActivationSubject: "Activate your account – Granary",
                EmailPasswordResetSubject: "Password reset – Granary",
                EmailAccountSetupSubject: "Granary – set up your account password",
                EmailChangeConfirmationSubject: "Confirm your email change – Granary",
                EmailSharedPantryInvitationSubjectFormat: "{0} invited you to the shared pantry '{1}'!",
                EmailContactConfirmationSubject: "We received your message – Granary",
                DefaultInviterName: "Household member",
                DefaultUserGreeting: "User",
                FallbackProductName: "Product",
                FallbackCategoryName: "Other")
        };

    public static BackendResourcePack ForLanguage(string? langCode)
    {
        var normalized = NormalizeLanguageCode(langCode);
        return Packs.TryGetValue(normalized, out var pack)
            ? pack
            : Packs[DefaultLanguageCode];
    }

    public static string NormalizeLanguageCode(string? langCode)
    {
        if (string.IsNullOrWhiteSpace(langCode))
        {
            return DefaultLanguageCode;
        }

        var trimmed = langCode.Trim().ToLowerInvariant();
        if (Packs.ContainsKey(trimmed))
        {
            return trimmed;
        }

        var primary = ExtractPrimarySubtag(trimmed);
        return Packs.ContainsKey(primary) ? primary : DefaultLanguageCode;
    }

    internal static string ExtractPrimarySubtag(string normalizedCode)
    {
        var separatorIndex = normalizedCode.IndexOfAny(['-', '_']);
        return separatorIndex > 0 ? normalizedCode[..separatorIndex] : normalizedCode;
    }
}
