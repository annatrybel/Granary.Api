using System.Text.Json;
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
        /// Pobiera wszystkie kategorie posortowane według kolejności wyświetlania.
        /// </summary>
        /// <returns>Lista kategorii wraz z adresami grafik.</returns>
        [HttpGet]
        [ProducesResponseType(typeof(IEnumerable<CategoryDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> GetAll()
        {
            return HandleServiceResult(await _categoryService.GetAllForAdminAsync());
        }

        /// <summary>
        /// Aktualizuje nazwę, kolejność i obraz kategorii.
        /// </summary>
        /// <remarks>
        /// Dla JSON pole ImageUrl przyjmuje bezpośredni adres obrazu. Ten sam adres obsługuje
        /// również multipart/form-data z polami Name, DisplayOrder, ImageUrl i ImageFile.
        /// </remarks>
        /// <param name="id">Identyfikator kategorii.</param>
        /// <param name="dto">Dane kategorii przesłane jako JSON.</param>
        /// <returns>Zaktualizowana kategoria.</returns>
        [HttpPut("{id:guid}")]
        [Consumes("application/json")]
        [ProducesResponseType(typeof(CategoryDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> UpdateJson(Guid id, [FromBody] UpdateCategoryJsonDto dto)
        {
            return HandleServiceResult(await _categoryService.UpdateAsync(id, dto, null, HttpContext.RequestAborted));
        }

        /// <summary>
        /// Aktualizuje nazwę, kolejność i obraz kategorii przesłany jako plik.
        /// </summary>
        /// <param name="id">Identyfikator kategorii.</param>
        /// <param name="dto">Dane kategorii i opcjonalny plik obrazu.</param>
        /// <returns>Zaktualizowana kategoria.</returns>
        [HttpPut("{id:guid}")]
        [Consumes("multipart/form-data")]
        [ApiExplorerSettings(IgnoreApi = true)]
        [ProducesResponseType(typeof(CategoryDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> UpdateForm(Guid id, [FromForm] UpdateCategoryDto dto)
        {
            Dictionary<string, string?>? translations = null;
            if (!string.IsNullOrWhiteSpace(dto.TranslationsJson))
            {
                try
                {
                    translations = JsonSerializer.Deserialize<Dictionary<string, string?>>(dto.TranslationsJson);
                }
                catch (JsonException)
                {
                    return HandleServiceResult(
                        Services.Results.ServiceResult<CategoryDto>.Validation(
                            "Category.InvalidTranslations",
                            "Nieprawidłowy format JSON dla tłumaczeń kategorii."));
                }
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
    }
}
