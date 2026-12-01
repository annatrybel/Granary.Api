namespace Granary.Api.Services.Localization;

public sealed record BackendResourcePack(
    string LanguageCode,
    string MainShoppingListName,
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
    string EmailContactConfirmationHeading,
    string EmailContactConfirmationGreetingFormat,
    string EmailContactConfirmationBodyFormat,
    string EmailSignatureTeam,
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
                MainShoppingListName: "Główna lista",
                ExpiryPushTitle: "Granary: Ważność produktu!",
                ExpiryPushTodayFormat: "{0} traci ważność dzisiaj!",
                ExpiryPushTomorrowFormat: "{0} traci ważność jutro!",
                ExpiryPushInDaysFormat: "{0} traci ważność za {1} dni",
                EmailAccountActivationSubject: "Aktywuj swoje konto – Smart Pantry",
                EmailPasswordResetSubject: "Reset hasła – Smart Pantry",
                EmailAccountSetupSubject: "Smart Pantry - ustaw hasło do swojego konta",
                EmailChangeConfirmationSubject: "Potwierdź zmianę adresu e-mail – Smart Pantry",
                EmailSharedPantryInvitationSubjectFormat: "{0} zaprasza Cię do wspólnej spiżarni '{1}'!",
                EmailContactConfirmationSubject: "Potwierdzenie otrzymania wiadomości – Smart Pantry",
                EmailContactConfirmationHeading: "Dziękujemy za kontakt!",
                EmailContactConfirmationGreetingFormat: "Witaj <strong>{0}</strong>,",
                EmailContactConfirmationBodyFormat: "Otrzymaliśmy Twoją wiadomość w sprawie: <em>{0}</em>. Nasz zespół odpowie na nią bezpośrednio na ten adres e-mail.",
                EmailSignatureTeam: "Zespół Smart Pantry",
                DefaultInviterName: "Współdomownik",
                DefaultUserGreeting: "Użytkowniku",
                FallbackProductName: "Produkt",
                FallbackCategoryName: "Inne"),

            ["en"] = new BackendResourcePack(
                LanguageCode: "en",
                MainShoppingListName: "Main List",
                ExpiryPushTitle: "Granary: Product expiring soon!",
                ExpiryPushTodayFormat: "{0} expires today!",
                ExpiryPushTomorrowFormat: "{0} expires tomorrow!",
                ExpiryPushInDaysFormat: "{0} expires in {1} days",
                EmailAccountActivationSubject: "Activate your account – Smart Pantry",
                EmailPasswordResetSubject: "Password reset – Smart Pantry",
                EmailAccountSetupSubject: "Smart Pantry – set up your account password",
                EmailChangeConfirmationSubject: "Confirm your email change – Smart Pantry",
                EmailSharedPantryInvitationSubjectFormat: "{0} invited you to the shared pantry '{1}'!",
                EmailContactConfirmationSubject: "We received your message – Smart Pantry",
                EmailContactConfirmationHeading: "Thank you for contacting us!",
                EmailContactConfirmationGreetingFormat: "Hi <strong>{0}</strong>,",
                EmailContactConfirmationBodyFormat: "We received your message regarding: <em>{0}</em>. Our team will reply directly to this email address.",
                EmailSignatureTeam: "The Smart Pantry Team",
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

        var separatorIndex = trimmed.IndexOfAny(['-', '_']);
        if (separatorIndex > 0)
        {
            var primary = trimmed[..separatorIndex];
            if (Packs.ContainsKey(primary))
            {
                return primary;
            }
        }

        return DefaultLanguageCode;
    }
}
