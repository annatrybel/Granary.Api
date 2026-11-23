using Granary.Api.Models.Dto.Languages;
using Granary.Api.Services.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Granary.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class LanguagesController : GranaryBaseController
    {
        private readonly ILocalizationService _localizationService;

        public LanguagesController(ILocalizationService localizationService)
        {
            _localizationService = localizationService;
        }

        [HttpGet]
        [ProducesResponseType(typeof(IReadOnlyList<LanguageDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<IReadOnlyList<LanguageDto>>> GetLanguages(CancellationToken ct)
        {
            var langs = await _localizationService.GetActiveLanguagesAsync(ct);
            return Ok(langs);
        }
    }
}
