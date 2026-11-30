using Granary.Api.Models.Dto.Translations;
using Granary.Api.Services.Ai;
using Granary.Api.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Granary.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class TranslationsController : GranaryBaseController
    {
        private readonly ILocalizationService _localizationService;
        private readonly IAiTranslationService _aiTranslationService;

        public TranslationsController(
            ILocalizationService localizationService,
            IAiTranslationService aiTranslationService)
        {
            _localizationService = localizationService;
            _aiTranslationService = aiTranslationService;
        }

        /// <summary>
        /// Pobiera słownik UI dla wskazanego języka (np. "en", "pl").
        /// </summary>
        [HttpGet("{langCode}")]
        [ProducesResponseType(typeof(IReadOnlyDictionary<string, string>), StatusCodes.Status200OK)]
        public async Task<IActionResult> GetTranslations(string langCode, CancellationToken ct)
        {
            var dict = await _localizationService.GetUiDictionaryAsync(langCode, ct);
            return Ok(dict);
        }

        /// <summary>
        /// Endpoint Administratora: synchronizuje wszystkie brakujące tłumaczenia przez Groq AI.
        /// </summary>
        [Authorize(Roles = "Administrator")]
        [HttpPost("sync-ai")]
        [ProducesResponseType(typeof(AiTranslationSyncResultDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> SyncTranslations(CancellationToken ct)
        {
            var result = await _aiTranslationService.SyncMissingTranslationsWithAiAsync(ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Synchronizuje bazowe klucze UI z pipeline'u frontendowego lub przez Administratora.
        /// Wymaga poprawnego nagłówka X-Deploy-Secret lub tokenu JWT z rolą Administrator.
        /// </summary>
        [Authorize(Policy = "DeploySecretOrAdmin")]
        [HttpPost("sync-catalog")]
        [ProducesResponseType(typeof(SyncTranslationsResultDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> SyncCatalogKeys([FromBody] SyncTranslationsPayloadDto payload, CancellationToken ct)
        {
            var result = await _localizationService.SyncUiCatalogKeysAsync(payload, ct);
            return HandleServiceResult(result);
        }
    }
}
