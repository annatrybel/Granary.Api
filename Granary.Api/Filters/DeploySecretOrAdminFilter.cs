using System.Security.Cryptography;
using System.Text;
using Granary.Api.Extensions;
using Granary.Api.Models.Settings;
using Granary.Api.Services.Errors;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Granary.Api.Filters;

public sealed class DeploySecretOrAdminFilter : IAsyncAuthorizationFilter
{
    private readonly DeploySecurityOptions _deploySecurityOptions;

    public DeploySecretOrAdminFilter(IOptions<DeploySecurityOptions> deploySecurityOptions)
    {
        _deploySecurityOptions = deploySecurityOptions.Value;
    }

    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated == true && user.IsInRole("Administrator"))
        {
            return Task.CompletedTask;
        }

        if (HasValidDeploySecret(context.HttpContext.Request.Headers))
        {
            return Task.CompletedTask;
        }

        var error = user.Identity?.IsAuthenticated == true
            ? CommonErrors.Forbidden("Brak uprawnień administratora do synchronizacji katalogu tłumaczeń.")
            : CommonErrors.Unauthorized();

        var problemDetails = ProblemDetailsHelper.CreateFromServiceError(context.HttpContext, error);
        context.Result = ProblemDetailsHelper.ToJsonResult(problemDetails);
        return Task.CompletedTask;
    }

    private bool HasValidDeploySecret(IHeaderDictionary headers)
    {
        var configuredSecret = _deploySecurityOptions.DeploySecret;
        if (string.IsNullOrWhiteSpace(configuredSecret) ||
            !headers.TryGetValue("X-Deploy-Secret", out var headerValues))
        {
            return false;
        }

        var providedSecret = headerValues.FirstOrDefault();
        if (string.IsNullOrEmpty(providedSecret))
        {
            return false;
        }

        var expectedBytes = Encoding.UTF8.GetBytes(configuredSecret);
        var providedBytes = Encoding.UTF8.GetBytes(providedSecret);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }
}
