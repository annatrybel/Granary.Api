namespace Granary.Api.Services.Errors
{
    public static class CommonErrors
    {
        public static ServiceError NotFound(string objectName, object id) =>
            ServiceError.NotFound($"{objectName}.NotFound", $"Obiekt '{objectName}' o identyfikatorze '{id}' nie został znaleziony.");

        public static ServiceError Conflict(string objectName, string details) =>
            ServiceError.Conflict($"{objectName}.Conflict", details);

        public static ServiceError Unauthorized() =>
            ServiceError.Unauthorized("Auth.Unauthorized", "Brak autoryzacji. Musisz być zalogowany, aby wykonać tę akcję.");

        public static ServiceError Forbidden(string details = "Brak uprawnień do wykonania tej operacji.") =>
            ServiceError.Forbidden("Auth.Forbidden", details);

        public static ServiceError BadRequest(string details = "Nieprawidłowe żądanie. Sprawdź poprawność wysłanych danych.") =>
            ServiceError.Validation("Request.BadRequest", details);

        public static ServiceError InternalServerError(string details = "Wystąpił nieoczekiwany błąd serwera.") =>
            ServiceError.Unexpected("Server.InternalError", details);

        public static ServiceError DataProcessingError(string details = "Wystąpił nieoczekiwany błąd podczas przetwarzania danych.") =>
            ServiceError.Unexpected("Server.DataProcessingError", details);

        public static ServiceError UpdateFailed(string objectName, object id, string? details = null)
        {
            string message = details ?? $"Nie udało się zaktualizować obiektu '{objectName}' o identyfikatorze '{id}'.";
            return ServiceError.Unexpected($"{objectName}.UpdateFailed", message);
        }

        public static ServiceError FetchFailed(string objectName, string? details = null)
        {
            string message = details ?? $"Wystąpił nieoczekiwany błąd podczas pobierania danych dla obiektu '{objectName}'.";
            return ServiceError.Unexpected($"{objectName}.FetchFailed", message);
        }
    }
}
