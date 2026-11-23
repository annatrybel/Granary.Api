using Granary.Api.Models.Dto;
using Granary.Api.Models.Dto.Recipes;
using Granary.Api.Services.Ai;
using Granary.Api.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Granary.Api.Controllers.User
{
    [ApiController]
    [Authorize]
    [Route("api/recipes")]
    [Produces("application/json")]
    public class RecipesController : GranaryBaseController
    {
        private readonly IRecipeService _recipeService;

        public RecipesController(IRecipeService recipeService)
        {
            _recipeService = recipeService;
        }

        /// <summary>
        /// Główny endpoint pobierania przepisów:
        /// Obsługuje stronicowanie (Infinite Scroll), filtry backendowe, wyszukiwanie oraz scope (all / favorites / custom).
        /// </summary>
        [HttpGet]
        [ProducesResponseType(typeof(PagedResult<RecipeMatchDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetRecipes([FromQuery] RecipeFilterQueryDto filter, CancellationToken ct)
        {
            var result = await _recipeService.GetFilteredRecipesAsync(CurrentActor.UserId, filter, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Pobiera pełne szczegóły wybranego przepisu (instrukcja krok po kroku, status składników ze spiżarni).
        /// </summary>
        [HttpGet("{id:guid}")]
        [ProducesResponseType(typeof(RecipeDetailDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetById(Guid id, [FromQuery] string lang = "pl", CancellationToken ct = default)
        {
            var result = await _recipeService.GetByIdAsync(CurrentActor.UserId, id, lang, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Przełącza status ulubionego (dodaje lub usuwa serduszko).
        /// </summary>
        [HttpPost("{id:guid}/favorite")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> ToggleFavorite(Guid id, CancellationToken ct)
        {
            var result = await _recipeService.ToggleFavoriteAsync(CurrentActor.UserId, id, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Głosowanie na przepis (łapka w górę / w dół).
        /// </summary>
        [HttpPost("{id:guid}/vote")]
        [ProducesResponseType(typeof(VoteResultDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Vote(Guid id, [FromBody] VoteRecipeRequest request, CancellationToken ct)
        {
            var result = await _recipeService.VoteRecipeAsync(CurrentActor.UserId, id, request.IsLike, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Tworzy nowy własny przepis powiązany z zalogowanym użytkownikiem.
        /// </summary>
        [HttpPost]
        [ProducesResponseType(typeof(RecipeDetailDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> CreateCustomRecipe([FromBody] CreateCustomRecipeDto dto, CancellationToken ct)
        {
            var result = await _recipeService.CreateCustomRecipeAsync(CurrentActor.UserId, dto, ct);
            return HandleServiceResult(result);
        }

        [HttpDelete("{id:guid}")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
        {
            var result = await _recipeService.DeleteRecipeAsync(CurrentActor.UserId, id, ct);
            return HandleServiceResult(result);
        }

        [HttpPut("{id:guid}")]
        [ProducesResponseType(typeof(RecipeDetailDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> Update(Guid id, [FromBody] CreateCustomRecipeDto dto, CancellationToken ct)
        {
            var result = await _recipeService.UpdateCustomRecipeAsync(CurrentActor.UserId, id, dto, ct);
            return HandleServiceResult(result);
        }

        [HttpPost("{id:guid}/cook")]
        [ProducesResponseType(typeof(IEnumerable<DeductedIngredientDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> Cook([FromRoute] Guid id, [FromQuery] string lang = "pl", CancellationToken ct = default)
        {
            var result = await _recipeService.CookRecipeAsync(CurrentActor.UserId, id, lang, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Generuje obraz potrawy przy użyciu sztucznej inteligencji.
        /// </summary>
        [HttpPost("generate-image")]
        [ProducesResponseType(typeof(GeneratedRecipeImageDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> GenerateRecipeImage(
            [FromBody] GenerateRecipeImageRequest request,
            [FromServices] IAiImageService imageService,
            CancellationToken ct)
        {
            var result = await imageService.GenerateRecipeImageAsync(request?.Title, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Pobiera słownik diet dla aplikacji mobilnej/webowej użytkownika.
        /// </summary>
        [HttpGet("diets")]
        [ProducesResponseType(typeof(IEnumerable<DietDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetDiets([FromQuery] string lang = "pl", CancellationToken ct = default)
        {
            var result = await _recipeService.GetDietsAsync(lang, ct);
            return HandleServiceResult(result);
        }
    }
}
