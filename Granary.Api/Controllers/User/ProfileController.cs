using Granary.Api.Models.Dto.Contact;
using Granary.Api.Models.Dto.Profile;
using Granary.Api.Services.Notifications;
using Granary.Api.Services.Profile;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Granary.Api.Controllers.User
{
    /// <summary>
    /// Zarządzanie profilem użytkownika, preferencjami, powiadomieniami i zaproszeniami do spiżarni.
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("api/profile")]
    [Produces("application/json")]
    public class ProfileController : GranaryBaseController
    {
        private readonly IProfileService _profileService;
        private readonly INotificationService _notificationService;

        public ProfileController(
            IProfileService profileService,
            INotificationService notificationService)
        {
            _profileService = profileService;
            _notificationService = notificationService;
        }

        /// <summary>
        /// Pobiera pełne dane profilowe zalogowanego użytkownika.
        /// </summary>
        /// <returns>Dane profilu (nazwa, email, avatar, motyw, język, preferencje).</returns>
        [HttpGet("me")]
        [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetMyProfile(CancellationToken ct)
        {
            var result = await _profileService.GetProfileAsync(CurrentActor.UserId, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Aktualizuje preferencję trybu ciemnego (Dark Mode).
        /// </summary>
        /// <param name="dto">Flaga określająca czy włączyć tryb ciemny.</param>
        /// <param name="ct">Token anulowania żądania.</param>
        [HttpPatch("dark-mode")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> UpdateDarkMode([FromBody] UpdateDarkModeDto dto, CancellationToken ct)
        {
            var result = await _profileService.UpdateDarkModeAsync(CurrentActor.UserId, dto.DarkMode, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Zmienia preferowany język interfejsu użytkownika.
        /// </summary>
        /// <param name="dto">Kod języka (np. "pl", "en").</param>
        /// <param name="ct">Token anulowania żądania.</param>
        [HttpPatch("language")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> UpdateLanguage([FromBody] UpdateLanguageDto dto, CancellationToken ct)
        {
            var result = await _profileService.UpdateLanguageAsync(CurrentActor.UserId, dto.Language, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Aktualizuje preferencję dietetyczną użytkownika.
        /// </summary>
        /// <param name="dto">Wybrana dieta (np. Standard, Wegetariańska, Wegańska itp.).</param>
        /// <param name="ct">Token anulowania żądania.</param>
        [HttpPatch("dietary-preference")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> UpdateDietaryPreference([FromBody] UpdateDietaryPreferenceDto dto, CancellationToken ct)
        {
            var result = await _profileService.UpdateDietaryPreferenceAsync(CurrentActor.UserId, dto.DietId, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Aktualizuje podstawowe dane profilu (nazwa użytkownika i/lub zdjęcie profilowe).
        /// </summary>
        /// <param name="dto">Formularz ze zaktualizowaną nazwą oraz opcjonalnym plikiem awatara.</param>
        /// <param name="ct">Token anulowania żądania.</param>
        /// <returns>Zaktualizowany URL awatara i nazwa użytkownika.</returns>
        [HttpPut("update-profile")]
        [Consumes("multipart/form-data")]
        [ProducesResponseType(typeof(UpdateProfileResponseDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> UpdateProfile([FromForm] UpdateProfileDto dto, CancellationToken ct)
        {
            var dietPatch = dto.DietId.HasValue || (Request.HasFormContentType && Request.Form.ContainsKey(nameof(UpdateProfileDto.DietId)))
                ? OptionalDietPatch.Set(dto.DietId)
                : OptionalDietPatch.Unchanged;
            await using var avatar = ToUploadedFile(dto.Avatar);
            var result = await _profileService.UpdateProfileAsync(
                CurrentActor.UserId,
                new UpdateProfileCommand(dto.Username, dietPatch, avatar),
                ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Inicjuje dwuetapową zmianę adresu e-mail (wymaga aktualnego hasła; wysyła link potwierdzający na nowy adres).
        /// </summary>
        [EnableRateLimiting("OutboundEmailPolicy")]
        [HttpPost("request-email-change")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> RequestEmailChange([FromBody] RequestEmailChangeDto dto, CancellationToken ct)
        {
            var result = await _profileService.RequestEmailChangeAsync(CurrentActor.UserId, dto, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Potwierdza zmianę adresu e-mail na podstawie tokena z wiadomości wysłanej na nowy adres.
        /// </summary>
        [AllowAnonymous]
        [EnableRateLimiting("LoginPolicy")]
        [HttpPost("confirm-email-change")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        public async Task<IActionResult> ConfirmEmailChange([FromBody] ConfirmEmailChangeDto dto, CancellationToken ct)
        {
            var result = await _profileService.ConfirmEmailChangeAsync(dto, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Ustawia hasło lokalne dla zalogowanego użytkownika, który nie posiada jeszcze hasła (np. konto Google).
        /// </summary>
        [HttpPost("set-password")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        public async Task<IActionResult> SetPassword([FromBody] SetPasswordDto dto, CancellationToken ct)
        {
            var result = await _profileService.SetPasswordAsync(CurrentActor.UserId, dto, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Wysyła e-mail z zaproszeniem do wspólnej spiżarni.
        /// </summary>
        /// <remarks>
        /// Generuje bezpieczny link prowadzący do aplikacji frontendowej umożliwiający dołączenie do spiżarni.
        /// </remarks>
        /// <param name="dto">Adres e-mail zapraszanej osoby oraz nazwa spiżarni.</param>
        /// <param name="ct">Token anulowania żądania.</param>
        [EnableRateLimiting("OutboundEmailPolicy")]
        [HttpPost("invite-member")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> InviteMember([FromBody] SendInvitationRequestDto dto, CancellationToken ct)
        {
            var result = await _profileService.SendInvitationAsync(CurrentActor.UserId, dto, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Wysyła wiadomość z formularza kontaktowego do administratora serwisu.
        /// </summary>
        /// <param name="dto">Treść zgłoszenia, temat oraz dane kontaktowe.</param>
        /// <param name="ct">Token anulowania żądania.</param>
        [EnableRateLimiting("OutboundEmailPolicy")]
        [HttpPost("contact")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> SendContactMessage([FromBody] ContactMessageDto dto, CancellationToken ct)
        {
            var result = await _profileService.SendContactMessageAsync(CurrentActor.UserId, dto, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Włącza lub wyłącza codzienne powiadomienia o kończącej się dacie ważności produktów.
        /// </summary>
        /// <param name="dto">Flaga określająca stan powiadomień.</param>
        /// <param name="ct">Token anulowania żądania.</param>
        [HttpPatch("notifications-settings")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> UpdateExpiryNotifications([FromBody] UpdateExpiryNotificationsDto dto, CancellationToken ct)
        {
            var result = await _notificationService.UpdateExpiryNotificationsAsync(CurrentActor.UserId, dto.ExpiryNotifications, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Pobiera listę powiadomień systemowych użytkownika.
        /// </summary>
        /// <param name="onlyUnread">Jeśli true, zwraca wyłącznie nieodczytane powiadomienia.</param>
        /// <param name="ct">Token anulowania żądania.</param>
        [HttpGet("notifications")]
        [ProducesResponseType(typeof(List<NotificationDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetNotifications([FromQuery] bool onlyUnread = true, CancellationToken ct = default)
        {
            var result = await _notificationService.GetUserNotificationsAsync(CurrentActor.UserId, onlyUnread, RequestLangCode, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Oznacza wybrane powiadomienie jako odczytane.
        /// </summary>
        /// <param name="id">Identyfikator powiadomienia.</param>
        /// <param name="ct">Token anulowania żądania.</param>
        [HttpPatch("notifications/{id:guid}/read")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> MarkNotificationAsRead([FromRoute] Guid id, CancellationToken ct)
        {
            var result = await _notificationService.MarkNotificationAsReadAsync(CurrentActor.UserId, id, ct);
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Pobiera publiczny klucz VAPID wymagany do subskrypcji WebPush w przeglądarce.
        /// </summary>
        [HttpGet("push-public-key")]
        [ProducesResponseType(typeof(PushPublicKeyDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetPushPublicKey()
        {
            var result = await _notificationService.GetPushPublicKeyAsync();
            return HandleServiceResult(result);
        }

        /// <summary>
        /// Zapisuje lub aktualizuje subskrypcję WebPush dla bieżącego urządzenia.
        /// </summary>
        /// <param name="dto">Dane subskrypcji WebPush (endpoint, klucze P256dh i Auth).</param>
        /// <param name="ct">Token anulowania żądania.</param>
        [HttpPost("push-subscription")]
        [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> SavePushSubscription([FromBody] PushSubscriptionDto dto, CancellationToken ct)
        {
            var result = await _notificationService.SavePushSubscriptionAsync(CurrentActor.UserId, dto, ct);
            return HandleServiceResult(result);
        }
    }
}
