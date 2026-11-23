using Granary.Api.Models.Dto;
using Granary.Api.Services.Interfaces;
using Granary.Api.Services.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Granary.Api.Models.Dto.Users;

namespace Granary.Api.Controllers.AdminPanel
{
    [ApiController]
    [Authorize(Roles = "Administrator")]
    [Route("api/adminPanel/users")]
    [Produces("application/json")]
    public class UserManagementController : GranaryBaseController
    {
        private readonly IUserManagementService _userManagementService;

        public UserManagementController(IUserManagementService userManagementService)
        {
            _userManagementService = userManagementService;
        }

        /// <summary>
        /// Pobiera listę wszystkich dostępnych ról w systemie (np. User, Administrator).
        /// </summary>
        [HttpGet("roles")]
        [ProducesResponseType(typeof(List<IdentityRole>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetAllRoles()
        {
            var result = await _userManagementService.GetAllRolesAsync();
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Pobiera listę użytkowników w formacie tabelarycznym (Server-side rendering).
        /// </summary>
        /// <param name="query">Parametry tabeli (wyszukiwanie, sortowanie, stronicowanie).</param>
        [HttpGet("get-all-users")]
        [ProducesResponseType(typeof(PagedResult<UserDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetAllUsers([FromQuery] PagedQueryDto query)
        {
            var serviceResponse = await _userManagementService.GetAllUsersAsync(query);
            return HandleServiceResult(serviceResponse);
        }

        /// <summary>
        /// Tworzy nowego użytkownika administracyjnie.
        /// </summary>
        /// <remarks>
        /// Konto powstaje z losowym hasłem, a użytkownik dostaje e-mail z linkiem do ustawienia własnego hasła (ważnym 24 h).
        /// Jeśli wysyłka e-maila się nie powiedzie, konto nie zostaje utworzone. Przypisuje wskazaną rolę.
        /// Zwykły administrator nie może utworzyć super-admina, chyba że jest to jawnie zablokowane logiką serwisu.
        /// </remarks>
        [HttpPost("create-user")]
        [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> CreateUser([FromBody] UserDto userDto)
        {
            var result = await _userManagementService.CreateUser(userDto, CurrentActor);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Aktualizuje dane istniejącego użytkownika (Nazwa, Email, Rola).
        /// </summary>
        [HttpPost("update-user")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> UpdateUser([FromBody] UserDto user)
        {
            var result = await _userManagementService.UpdateUser(user);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Blokuje użytkownika na stałe (Lockout).
        /// </summary>
        /// <remarks>
        /// Nie można zablokować własnego konta.
        /// </remarks>
        [HttpPost("lock-user/{userId}")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> LockUser([FromRoute] string? userId)
        {
            if (ValidateUserId(userId) is { } invalidResult)
            {
                return invalidResult;
            }

            var result = await _userManagementService.LockUser(userId!, CurrentActor);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Odblokowuje użytkownika.
        /// </summary>
        [HttpPost("unlock-user/{userId}")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> UnlockUser([FromRoute] string? userId)
        {
            if (ValidateUserId(userId) is { } invalidResult)
            {
                return invalidResult;
            }

            var result = await _userManagementService.UnlockUser(userId!);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Pobiera szczegóły pojedynczego użytkownika (wraz z rolą).
        /// </summary>
        [HttpGet("get-user-by-id")]
        [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetUserById([FromQuery] string? userId = null)
        {
            if (ValidateUserId(userId, "Nieprawidłowy parametr: ID użytkownika nie może być puste.") is { } invalidResult)
            {
                return invalidResult;
            }

            var result = await _userManagementService.GetUserById(userId!);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Wysyła ponownie link aktywacyjny (do ustawienia hasła) dla nieaktywnego konta.
        /// </summary>
        [HttpPost("resend-setup-link/{userId}")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> ResendSetupLink([FromRoute] string? userId)
        {
            if (ValidateUserId(userId) is { } invalidResult)
            {
                return invalidResult;
            }

            var result = await _userManagementService.ResendSetupLinkAsync(userId!);
            return HandleServiceResult(result);
        }

        private IActionResult? ValidateUserId(string? userId, string message = "Nieprawidłowy identyfikator użytkownika")
        {
            return string.IsNullOrWhiteSpace(userId)
                ? HandleServiceResult(ServiceResult.Validation("UserMgmt.UserIdRequired", message))
                : null;
        }
    }
}
