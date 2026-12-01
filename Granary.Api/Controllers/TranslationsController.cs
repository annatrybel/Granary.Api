using Granary.Api.Models.Dto.Translations;
using Granary.Api.Services.Ai;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Granary.Api.Controllers
{
    [ApiController]
    [Authorize(Roles = "Administrator")]
    [Route("api/[controller]")]
    public class TranslationsController : GranaryBaseController
    {
        private readonly IAiTranslationSyncCoordinator _syncCoordinator;

        public TranslationsController(IAiTranslationSyncCoordinator syncCoordinator)
        {
            _syncCoordinator = syncCoordinator;
        }

        /// <summary>
        /// Endpoint Administratora: uruchamia asynchroniczną synchronizację brakujących tłumaczeń encji domenowych przez Groq AI.
        /// </summary>       
        [HttpPost("sync-ai")]
        [ProducesResponseType(typeof(AiTranslationSyncStatusDto), StatusCodes.Status202Accepted)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> SyncTranslations(CancellationToken ct)
        {
            var result = await _syncCoordinator.EnqueueSyncAsync(ct);
            return HandleServiceResult(result, customStatusCode: StatusCodes.Status202Accepted);
        }

        /// <summary>
        /// Endpoint Administratora: zwraca aktualny status i postęp asynchronicznej synchronizacji tłumaczeń AI.
        /// </summary>
        [HttpGet("sync-ai/status")]
        [ProducesResponseType(typeof(AiTranslationSyncStatusDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        public IActionResult GetSyncStatus()
        {
            return Ok(_syncCoordinator.GetStatus());
        }
    }
}
