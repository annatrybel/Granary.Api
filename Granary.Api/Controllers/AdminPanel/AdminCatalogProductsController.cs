using Granary.Api.Controllers;
using Granary.Api.Models.Dto;
using Granary.Api.Models.Dto.Catalog;
using Granary.Api.Services.Catalog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Granary.Api.Controllers.AdminPanel
{
    [ApiController]
    [Authorize(Roles = "Administrator")]
    [Route("api/admin/catalog-products")]
    [Produces("application/json")]
    public class AdminCatalogProductsController : GranaryBaseController
    {
        private readonly ICatalogProductService _catalogService;

        public AdminCatalogProductsController(ICatalogProductService catalogService)
        {
            _catalogService = catalogService;
        }

        /// <summary>
        /// Pobiera stronę produktów z całego katalogu (łącznie z produktami użytkowników) dla panelu administratora.
        /// Obsługuje filtrowanie po nazwie, kategorii oraz typie (system / custom).
        /// </summary>
        [HttpGet]
        [ProducesResponseType(typeof(AdminCatalogProductsPageDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> GetAll([FromQuery] AdminCatalogProductsQueryDto query)
        {
            var result = await _catalogService.SearchForAdminAsync(query, RequestLangCode, HttpContext.RequestAborted);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Dodaje oficjalny, globalny produkt systemowy do bazy.
        /// </summary>
        [HttpPost]
        [ProducesResponseType(typeof(CatalogProductDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> CreateGlobal([FromBody] CreateOrUpdateCatalogProductDto dto)
        {
            var result = await _catalogService.CreateAsync(dto, CurrentActor, HttpContext.RequestAborted);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Edytuje oficjalny produkt w katalogu systemowym (bezpośrednia edycja produktu customowego użytkownika zwraca 409).
        /// </summary>
        [HttpPut("{id:guid}")]
        [ProducesResponseType(typeof(CatalogProductDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> UpdateGlobal(Guid id, [FromBody] CreateOrUpdateCatalogProductDto dto)
        {
            var result = await _catalogService.UpdateAsync(id, dto, CurrentActor, HttpContext.RequestAborted);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Przekształca prywatny (customowy) produkt użytkownika w oficjalny produkt katalogowy.
        /// </summary>
        [HttpPost("{id:guid}/promote")]
        [ProducesResponseType(typeof(CatalogProductDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> PromoteCustom(Guid id, [FromBody] CreateOrUpdateCatalogProductDto? dto = null)
        {
            var result = await _catalogService.PromoteAsync(id, dto, HttpContext.RequestAborted);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Usuwa dowolny produkt z katalogu systemowego (jeśli nie posiada aktywnych powiązań).
        /// </summary>
        [HttpDelete("{id:guid}")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> DeleteGlobal(Guid id)
        {
            var result = await _catalogService.DeleteAsync(id, CurrentActor, HttpContext.RequestAborted);
            return HandleServiceResult(result);
        }
    }
}