using Granary.Api.Services.Errors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Granary.Api.Extensions;

public static class ProblemDetailsHelper
{
    public const string ProblemContentType = "application/problem+json";

    public static ProblemDetails CreateFromServiceError(HttpContext httpContext, ServiceError error)
    {
        var (statusCode, title) = error.Kind switch
        {
            ErrorKind.Validation => (StatusCodes.Status400BadRequest, "Bad Request"),
            ErrorKind.Unauthorized => (StatusCodes.Status401Unauthorized, "Unauthorized"),
            ErrorKind.Forbidden => (StatusCodes.Status403Forbidden, "Forbidden"),
            ErrorKind.NotFound => (StatusCodes.Status404NotFound, "Not Found"),
            ErrorKind.Conflict => (StatusCodes.Status409Conflict, "Conflict"),
            ErrorKind.ExternalFailure => (StatusCodes.Status502BadGateway, "Bad Gateway"),
            ErrorKind.Unexpected => (StatusCodes.Status500InternalServerError, "Internal Server Error"),
            ErrorKind.RateLimited => (StatusCodes.Status429TooManyRequests, "Too Many Requests"),
            _ => (StatusCodes.Status400BadRequest, "Bad Request")
        };

        var errorType = string.IsNullOrWhiteSpace(error.Code) ? "Request.Error" : error.Code;
        var instance = $"{httpContext.Request.Method} {httpContext.Request.Path}";

        var problemDetails = new ProblemDetails
        {
            Detail = error.Description,
            Instance = instance,
            Type = errorType,
            Title = title,
            Status = statusCode
        };

        problemDetails.Extensions["traceId"] = httpContext.TraceIdentifier;
        return problemDetails;
    }

    public static ValidationProblemDetails CreateFromModelState(
        HttpContext httpContext,
        ModelStateDictionary modelState)
    {
        var firstError = modelState.Values
            .SelectMany(v => v.Errors)
            .Select(e => e.ErrorMessage)
            .FirstOrDefault(msg => !string.IsNullOrWhiteSpace(msg));

        var problemDetails = new ValidationProblemDetails(modelState)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Bad Request",
            Type = "Validation.Failed",
            Detail = firstError ?? "Nieprawidłowe dane wejściowe.",
            Instance = $"{httpContext.Request.Method} {httpContext.Request.Path}"
        };
        problemDetails.Extensions["traceId"] = httpContext.TraceIdentifier;
        return problemDetails;
    }

    public static JsonResult ToJsonResult(ProblemDetails problemDetails)
    {
        return new JsonResult(problemDetails)
        {
            StatusCode = problemDetails.Status,
            ContentType = ProblemContentType
        };
    }

    public static async Task WriteAsync(
        HttpContext httpContext,
        ProblemDetails problemDetails,
        CancellationToken cancellationToken = default)
    {
        httpContext.Response.StatusCode = problemDetails.Status ?? StatusCodes.Status500InternalServerError;
        httpContext.Response.ContentType = ProblemContentType;
        await httpContext.Response.WriteAsJsonAsync(
            problemDetails,
            options: null,
            contentType: ProblemContentType,
            cancellationToken: cancellationToken);
    }
}
