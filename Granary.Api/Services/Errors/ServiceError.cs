namespace Granary.Api.Services.Errors
{
    public enum ErrorKind
    {
        None = 0,
        Validation = 1,
        Unauthorized = 2,
        Forbidden = 3,
        NotFound = 4,
        Conflict = 5,
        ExternalFailure = 6,
        Unexpected = 7,
        RateLimited = 8
    }

    public sealed record ServiceError(
        string Code,
        string Description,
        ErrorKind Kind)
    {
        public static readonly ServiceError None = new(string.Empty, string.Empty, ErrorKind.None);

        public static ServiceError Validation(string code, string description)
            => new(code, description, ErrorKind.Validation);

        public static ServiceError Unauthorized(string code, string description)
            => new(code, description, ErrorKind.Unauthorized);

        public static ServiceError Forbidden(string code, string description)
            => new(code, description, ErrorKind.Forbidden);

        public static ServiceError NotFound(string code, string description)
            => new(code, description, ErrorKind.NotFound);

        public static ServiceError Conflict(string code, string description)
            => new(code, description, ErrorKind.Conflict);

        public static ServiceError External(string code, string description)
            => new(code, description, ErrorKind.ExternalFailure);

        public static ServiceError Unexpected(string code, string description)
            => new(code, description, ErrorKind.Unexpected);

        public static ServiceError RateLimited(string code, string description)
            => new(code, description, ErrorKind.RateLimited);
    }
}
