using System.Text.Json;
using Granary.Api.Models.Dto;
using Granary.Api.Models.Dto.Catalog;
using Granary.Api.Services.Catalog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Granary.Api.Controllers.AdminPanel
{
    /// <summary>
    /// Zarządza kategoriami produktów w panelu administratora.
    /// </summary>
    [ApiController]
    [Authorize(Roles = "Administrator")]
    [Route("api/admin/categories")]
    [Produces("application/json")]
    public class AdminCategoriesController : GranaryBaseController
    {
        private readonly IAdminCategoryService _categoryService;

        public AdminCategoriesController(IAdminCategoryService categoryService)
        {
            _categoryService = categoryService;
        }

        /// <summary>
        /// Pobiera stronicowaną listę kategorii z obsługą wyszukiwania i lokalizacji.
        /// </summary>
        [HttpGet]
        [ProducesResponseType(typeof(PagedResult<CategoryDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> GetAll([FromQuery] AdminCategoriesQueryDto query)
        {
            return HandleServiceResult(
                await _categoryService.GetAllForAdminAsync(query, RequestLangCode, HttpContext.RequestAborted));
        }

        /// <summary>
        /// Tworzy nową kategorię produktów (JSON).
        /// </summary>
        [HttpPost]
        [Consumes("application/json")]
        [ProducesResponseType(typeof(CategoryDto), StatusCodes.Status201Created)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        public async Task<IActionResult> CreateJson([FromBody] UpdateCategoryJsonDto dto)
        {
            var result = await _categoryService.CreateAsync(dto, null, HttpContext.RequestAborted);
            return HandleServiceResult(result, StatusCodes.Status201Created);
        }

        /// <summary>
        /// Tworzy nową kategorię produktów wraz z opcjonalnym plikiem obrazu (multipart/form-data).
        /// </summary>
        [HttpPost]
        [Consumes("multipart/form-data")]
        [ApiExplorerSettings(IgnoreApi = true)]
        [ProducesResponseType(typeof(CategoryDto), StatusCodes.Status201Created)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> CreateForm([FromForm] UpdateCategoryDto dto)
        {
            if (!TryDeserializeTranslations(dto.TranslationsJson, out var translations))
            {
                return HandleServiceResult(
                    Services.Results.ServiceResult<CategoryDto>.Validation(
                        "Category.InvalidTranslations",
                        "Nieprawidłowy format JSON dla tłumaczeń kategorii."));
            }

            var jsonDto = new UpdateCategoryJsonDto(
                dto.Name ?? string.Empty,
                dto.DisplayOrder,
                dto.ImageUrl,
                dto.IsPantryStaple,
                translations);

            await using var imageFile = ToUploadedFile(dto.ImageFile);
            var result = await _categoryService.CreateAsync(jsonDto, imageFile, HttpContext.RequestAborted);
            return HandleServiceResult(result, StatusCodes.Status201Created);
        }

        /// <summary>
        /// Aktualizuje nazwę, kolejność i obraz kategorii.
        /// </summary>
        [HttpPut("{id:guid}")]
        [Consumes("application/json")]
        [ProducesResponseType(typeof(CategoryDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        public async Task<IActionResult> UpdateJson(Guid id, [FromBody] UpdateCategoryJsonDto dto)
        {
            return HandleServiceResult(await _categoryService.UpdateAsync(id, dto, null, HttpContext.RequestAborted));
        }

        /// <summary>
        /// Aktualizuje nazwę, kolejność i obraz kategorii przesłany jako plik.
        /// </summary>
        [HttpPut("{id:guid}")]
        [Consumes("multipart/form-data")]
        [ApiExplorerSettings(IgnoreApi = true)]
        [ProducesResponseType(typeof(CategoryDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> UpdateForm(Guid id, [FromForm] UpdateCategoryDto dto)
        {
            if (!TryDeserializeTranslations(dto.TranslationsJson, out var translations))
            {
                return HandleServiceResult(
                    Services.Results.ServiceResult<CategoryDto>.Validation(
                        "Category.InvalidTranslations",
                        "Nieprawidłowy format JSON dla tłumaczeń kategorii."));
            }

            var jsonDto = new UpdateCategoryJsonDto(
                dto.Name ?? string.Empty,
                dto.DisplayOrder,
                dto.ImageUrl,
                dto.IsPantryStaple,
                translations);

            await using var imageFile = ToUploadedFile(dto.ImageFile);
            return HandleServiceResult(await _categoryService.UpdateAsync(id, jsonDto, imageFile, HttpContext.RequestAborted));
        }

        /// <summary>
        /// Usuwa nieużywaną kategorię produktów oraz jej powiązaną grafikę ze storage.
        /// </summary>
        [HttpDelete("{id:guid}")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        public async Task<IActionResult> Delete(Guid id)
        {
            return HandleServiceResult(await _categoryService.DeleteAsync(id, HttpContext.RequestAborted));
        }

        private static bool TryDeserializeTranslations(
            string? translationsJson,
            out Dictionary<string, string?>? translations)
        {
            translations = null;
            if (string.IsNullOrWhiteSpace(translationsJson))
            {
                return true;
            }

            try
            {
                translations = JsonSerializer.Deserialize<Dictionary<string, string?>>(translationsJson);
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }
    }
}
