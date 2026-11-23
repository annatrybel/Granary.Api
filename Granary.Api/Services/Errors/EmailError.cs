namespace Granary.Api.Services.Errors
{
    public static class EmailError
    {
        private const string ObjectName = "Email";

        public static ServiceError ConfigurationError() =>
            ServiceError.Unexpected($"{ObjectName}.ConfigurationError", "Błąd konfiguracji serwera. Nie można wysłać wiadomości.");

        public static ServiceError SendFailed() =>
            ServiceError.External($"{ObjectName}.SendFailed", "Wystąpił błąd podczas wysyłania wiadomości. Spróbuj ponownie później.");
    }
}
