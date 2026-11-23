using Granary.Api.Services.Errors;

namespace Granary.Api.Services.Results
{
    public class ServiceResult
    {
        private ServiceResult(bool isSuccess, ServiceError error)
        {
            if (isSuccess && error != ServiceError.None || !isSuccess && error == ServiceError.None)
            {
                throw new ArgumentException("Invalid error", nameof(error));
            }

            IsSuccess = isSuccess;
            Error = error;
        }

        public bool IsSuccess { get; }

        public bool IsFailure => !IsSuccess;

        public ServiceError Error { get; }

        public static ServiceResult Success()
            => new(true, ServiceError.None);

        public static ServiceResult Failure(ServiceError error)
            => new(false, error);

        public static ServiceResult Validation(string code, string description)
            => new(false, ServiceError.Validation(code, description));
    }

    public class ServiceResult<T>
    {
        private ServiceResult(T data, bool isSuccess, ServiceError error)
        {
            if (isSuccess && error != ServiceError.None || !isSuccess && error == ServiceError.None)
            {
                throw new ArgumentException("Invalid error", nameof(error));
            }

            IsSuccess = isSuccess;
            Error = error;
            Data = data;
        }

        public T Data { get; }

        public bool IsSuccess { get; }

        public bool IsFailure => !IsSuccess;

        public ServiceError Error { get; }

        public static ServiceResult<T> Success(T data)
            => new(data, true, ServiceError.None);

        public static ServiceResult<T> Failure(ServiceError error)
            => new(default!, false, error);

        public static ServiceResult<T> Validation(string code, string description)
            => new(default!, false, ServiceError.Validation(code, description));

        public static ServiceResult<T> NotFound(string code, string description)
            => new(default!, false, ServiceError.NotFound(code, description));
    }

}
