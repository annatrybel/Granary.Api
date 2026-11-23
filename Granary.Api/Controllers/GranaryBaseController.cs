using Granary.Api.Extensions;
using Granary.Api.Services.Auth;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Responses;
using Granary.Api.Services.Results;
using Granary.Api.Services.Storage;
using Microsoft.AspNetCore.Mvc;

namespace Granary.Api.Controllers
{
    public abstract class GranaryBaseController : ControllerBase
    {
        protected GranaryBaseController() : base() { }

        protected ActorContext CurrentActor => new(User.GetUserId(), User.IsInRole("Administrator"));

        protected static UploadedFile? ToUploadedFile(IFormFile? file)
            => file is null
                ? null
                : new UploadedFile(
                    file.OpenReadStream(),
                    file.ContentType ?? string.Empty,
                    file.FileName,
                    file.Length);

        #region Obsługa Wyników Serwisów (ServiceResult)

        protected IActionResult HandleServiceResult<T>(ServiceResult<T> serviceResult, int? customStatusCode = null)
        {
            if (serviceResult.IsSuccess)
            {
                return customStatusCode.HasValue
                    ? StatusCode(customStatusCode.Value, serviceResult.Data)
                    : Ok(serviceResult.Data);
            }

            return ProblemFromError(serviceResult.Error);
        }

        protected IActionResult HandleServiceResult(ServiceResult serviceResult, int? customStatusCode = null)
        {
            if (serviceResult.IsSuccess)
            {
                return customStatusCode.HasValue ? StatusCode(customStatusCode.Value) : Ok();
            }

            return ProblemFromError(serviceResult.Error);
        }

        protected IActionResult HandleFileResult(ServiceResult<FileMemoryStreamResponse> serviceResult)
        {
            if (serviceResult.IsSuccess)
            {
                var fileData = serviceResult.Data;
                return File(fileData.MemoryStream, fileData.ContentType, fileData.FileDownloadName);
            }

            return ProblemFromError(serviceResult.Error);
        }

        protected IActionResult HandleFileResult(ServiceResult<FileByteArrayResponse> serviceResult)
        {
            if (serviceResult.IsSuccess)
            {
                var fileData = serviceResult.Data;
                return File(fileData.Bytes, fileData.ContentType, fileData.FileDownloadName);
            }

            return ProblemFromError(serviceResult.Error);
        }

        private JsonResult ProblemFromError(ServiceError error)
            => ProblemDetailsHelper.ToJsonResult(
                ProblemDetailsHelper.CreateFromServiceError(HttpContext, error));

        #endregion
    }
}
