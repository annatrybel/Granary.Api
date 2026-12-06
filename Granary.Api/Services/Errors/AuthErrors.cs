namespace Granary.Api.Services.Errors
{
    public static class AuthErrors
    {
        public static ServiceError EmailRequired() =>
            ServiceError.Validation("Auth.EmailRequired", "Adres e-mail jest wymagany.");

        public static ServiceError UserAlreadyExists() =>
            ServiceError.Conflict("Auth.UserExists", "Użytkownik o podanym adresie e-mail już istnieje.");

        public static ServiceError UsernameTaken() =>
            ServiceError.Conflict("Auth.UsernameTaken", "Ta nazwa użytkownika jest już zajęta.");

        public static ServiceError InvalidUsername(string? details = null) =>
            ServiceError.Validation("Auth.InvalidUsername", details ?? "Nazwa użytkownika zawiera niedozwolone znaki.");

        public static ServiceError UserCreationFailed(string? details = null) =>
            ServiceError.Validation("Auth.CreationFailed", details ?? "Nie udało się utworzyć konta użytkownika.");

        public static ServiceError InvalidCredentials() =>
            ServiceError.Validation("Auth.InvalidCredentials", "Nieprawidłowy adres e-mail lub hasło.");

        public static ServiceError ExternalAuthFailed(string provider) =>
            ServiceError.External("Auth.ExternalFailed", $"Nie udało się pobrać danych od dostawcy {provider}.");

        public static ServiceError AccountLinkingFailed() =>
            ServiceError.Validation("Auth.LinkFailed", "Nie udało się powiązać konta zewnętrznego.");
    }
}
