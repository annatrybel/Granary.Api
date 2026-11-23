using Granary.Api.Services.Errors;
using Microsoft.AspNetCore.Diagnostics;

namespace Granary.Api.Extensions;

public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var serviceError = exception is UnauthorizedAccessException
            ? CommonErrors.Unauthorized()
            : CommonErrors.InternalServerError();

        if (serviceError.Kind == ErrorKind.Unauthorized)
        {
            logger.LogWarning(
                exception,
                "Odmowa dostępu (401) podczas obsługi {Method} {Path} (TraceId: {TraceId})",
                httpContext.Request.Method,
                httpContext.Request.Path,
                httpContext.TraceIdentifier);
        }
        else
        {
            logger.LogError(
                exception,
                "Nieobsłużony wyjątek podczas obsługi {Method} {Path} (TraceId: {TraceId})",
                httpContext.Request.Method,
                httpContext.Request.Path,
                httpContext.TraceIdentifier);
        }

        var problemDetails = ProblemDetailsHelper.CreateFromServiceError(httpContext, serviceError);
        await ProblemDetailsHelper.WriteAsync(httpContext, problemDetails, cancellationToken);

        return true;
    }
}
