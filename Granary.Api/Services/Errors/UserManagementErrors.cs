namespace Granary.Api.Services.Errors
{
    public static class UserManagementErrors
    {
        public static ServiceError RoleNotFound(string roleId) =>
            ServiceError.NotFound("UserMgmt.RoleNotFound", $"Nie znaleziono roli o identyfikatorze '{roleId}'.");

        public static ServiceError CannotLockSelf() =>
            ServiceError.Validation("UserMgmt.SelfAction", "Nie można zablokować własnego konta.");

        public static ServiceError CannotCreateAdminWithoutPrivileges() =>
            ServiceError.Forbidden("Auth.PrivilegesRequired", "Brak uprawnień. Tylko administratorzy mogą tworzyć konta administratorów.");

        public static ServiceError UpdateFailed(string details) =>
            ServiceError.Validation("UserMgmt.UpdateFailed", details);

        public static ServiceError CreateFailed(string details) =>
            ServiceError.Validation("UserMgmt.CreateFailed", details);
    }
}
