using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto.Contact;
using Granary.Api.Models.Dto.Profile;
using Granary.Api.Models.Dto.Recipes;
using Granary.Api.Services.Auth;
using Granary.Api.Services.Email;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Results;
using Granary.Api.Services.Storage;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Profile
{
    public class ProfileService : IProfileService
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IFileStorageService _fileStorageService;
        private readonly IEmailService _emailService;
        private readonly ILocalizationService _localizationService;
        private readonly ILogger<ProfileService> _logger;
        private readonly GranaryDbContext _dbContext;
        private readonly IFrontendUrlBuilder _frontendUrlBuilder;
        private readonly TimeProvider _timeProvider;

        public ProfileService(
            UserManager<ApplicationUser> userManager,
            IFileStorageService fileStorageService,
            IEmailService emailService,
            ILocalizationService localizationService,
            ILogger<ProfileService> logger,
            GranaryDbContext dbContext,
            IFrontendUrlBuilder frontendUrlBuilder,
            TimeProvider timeProvider)
        {
            _userManager = userManager;
            _fileStorageService = fileStorageService;
            _emailService = emailService;
            _localizationService = localizationService;
            _logger = logger;
            _dbContext = dbContext;
            _frontendUrlBuilder = frontendUrlBuilder;
            _timeProvider = timeProvider;
        }

        public async Task<ServiceResult<UserProfileDto>> GetProfileAsync(Guid userId, CancellationToken ct = default)
        {
            var user = await _dbContext.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == userId, ct);

            if (user == null)
            {
                return ServiceResult<UserProfileDto>.NotFound("User.NotFound", "Użytkownik nie istnieje.");
            }

            DietDto? dietDto = null;
            if (user.DietId.HasValue)
            {
                var targetLangId = (await _localizationService.ResolveLanguageAsync(user.Language, ct)).Id;
                var dietId = user.DietId.Value;
                dietDto = await _dbContext.Diets
                    .AsNoTracking()
                    .Where(d => d.Id == dietId)
                    .Select(d => new DietDto
                    {
                        Id = d.Id,
                        Code = d.Code,
                        Name = d.Translations
                            .Where(t => t.LanguageId == targetLangId)
                            .Select(t => t.Name)
                            .FirstOrDefault() ?? d.Name
                    })
                    .FirstOrDefaultAsync(ct);
            }

            return ServiceResult<UserProfileDto>.Success(new UserProfileDto
            {
                Id = user.Id,
                UserName = user.UserName ?? string.Empty,
                Email = user.Email ?? string.Empty,
                AvatarUrl = user.AvatarUrl,
                DarkMode = user.DarkMode,
                Language = user.Language,
                ExpiryNotifications = user.ExpiryNotifications,
                HasPassword = !string.IsNullOrEmpty(user.PasswordHash),
                DietId = user.DietId,
                Diet = dietDto
            });
        }

        public async Task<ServiceResult<UpdateProfileResponseDto>> UpdateProfileAsync(
            Guid userId,
            UpdateProfileCommand command,
            CancellationToken ct = default)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
            {
                return ServiceResult<UpdateProfileResponseDto>.NotFound("User.NotFound", "Nie znaleziono użytkownika.");
            }

            if (command.Avatar is { Length: 0 })
            {
                return ServiceResult<UpdateProfileResponseDto>.Validation("Profile.AvatarEmpty", "Przesłany plik awatara jest pusty.");
            }

            if (command.Diet is { IsSpecified: true, DietId: { } targetDietId })
            {
                var dietExists = await _dbContext.Diets.AnyAsync(d => d.Id == targetDietId, ct);
                if (!dietExists)
                {
                    return ServiceResult<UpdateProfileResponseDto>.NotFound("Diet.NotFound", "Wybrana dieta nie istnieje w słowniku.");
                }
            }

            var usernameError = await ValidateAndApplyUsernameAsync(user, command.Username);
            if (usernameError is not null)
            {
                return ServiceResult<UpdateProfileResponseDto>.Failure(usernameError);
            }

            string? previousAvatarUrl = null;
            string? newAvatarUrl = null;
            if (command.Avatar is not null)
            {
                var uploadResult = await ValidateAndUploadAvatarAsync(command.Avatar, ct);
                if (uploadResult.IsFailure)
                {
                    return ServiceResult<UpdateProfileResponseDto>.Failure(uploadResult.Error);
                }

                previousAvatarUrl = user.AvatarUrl;
                newAvatarUrl = uploadResult.Data;
                user.AvatarUrl = newAvatarUrl;
            }

            if (command.Diet.IsSpecified)
            {
                user.DietId = command.Diet.DietId;
            }

            var updateResult = await _userManager.UpdateAsync(user);
            if (!updateResult.Succeeded)
            {
                if (!string.IsNullOrWhiteSpace(newAvatarUrl))
                {
                    await _fileStorageService.DeleteFileAsync(newAvatarUrl, ct);
                }

                return ServiceResult<UpdateProfileResponseDto>.Failure(CommonErrors.UpdateFailed("Profile", userId));
            }

            if (newAvatarUrl is not null && _fileStorageService.IsManagedUrl(previousAvatarUrl))
            {
                await _fileStorageService.DeleteFileAsync(previousAvatarUrl, ct);
            }

            _logger.LogInformation("Zaktualizowano profil użytkownika {UserId}", userId);
            return ServiceResult<UpdateProfileResponseDto>.Success(
                new UpdateProfileResponseDto(user.AvatarUrl, user.UserName));
        }

        public async Task<ServiceResult<bool>> UpdateDarkModeAsync(
            Guid userId,
            bool darkMode,
            CancellationToken ct = default)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
            {
                return ServiceResult<bool>.NotFound("User.NotFound", "Nie znaleziono użytkownika.");
            }

            user.DarkMode = darkMode;
            var updateResult = await _userManager.UpdateAsync(user);

            return updateResult.Succeeded
                ? ServiceResult<bool>.Success(true)
                : ServiceResult<bool>.Failure(CommonErrors.UpdateFailed("Profile", userId));
        }

        public async Task<ServiceResult<bool>> UpdateLanguageAsync(
            Guid userId,
            string language,
            CancellationToken ct = default)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
            {
                return ServiceResult<bool>.NotFound("User.NotFound", "Nie znaleziono użytkownika.");
            }

            if (string.IsNullOrWhiteSpace(language))
            {
                return ServiceResult<bool>.Validation("Profile.LanguageRequired", "Kod języka jest wymagany.");
            }

            var matchedLang = await _localizationService.TryResolveActiveLanguageAsync(language, ct);
            if (matchedLang is null)
            {
                return ServiceResult<bool>.Validation(
                    "Profile.UnsupportedLanguage",
                    "Wybrany język nie jest obsługiwany lub jest nieaktywny.");
            }

            user.Language = matchedLang.Code;
            var updateResult = await _userManager.UpdateAsync(user);

            return updateResult.Succeeded
                ? ServiceResult<bool>.Success(true)
                : ServiceResult<bool>.Failure(CommonErrors.UpdateFailed("Profile", userId));
        }

        public async Task<ServiceResult<bool>> UpdateDietaryPreferenceAsync(
            Guid userId,
            Guid? dietId,
            CancellationToken ct = default)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
            {
                return ServiceResult<bool>.NotFound("User.NotFound", "Nie znaleziono użytkownika.");
            }

            if (dietId.HasValue)
            {
                var dietExists = await _dbContext.Diets.AnyAsync(d => d.Id == dietId.Value, ct);
                if (!dietExists)
                {
                    return ServiceResult<bool>.NotFound("Diet.NotFound", "Wybrana dieta nie istnieje w słowniku.");
                }
            }

            user.DietId = dietId;
            var updateResult = await _userManager.UpdateAsync(user);

            return updateResult.Succeeded
                ? ServiceResult<bool>.Success(true)
                : ServiceResult<bool>.Failure(CommonErrors.UpdateFailed("Profile", userId));
        }

        public async Task<ServiceResult<bool>> SendInvitationAsync(
            Guid userId,
            SendInvitationRequestDto dto,
            CancellationToken ct = default)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
            {
                return ServiceResult<bool>.NotFound("User.NotFound", "Nie znaleziono użytkownika.");
            }

            var recipient = await _userManager.FindByEmailAsync(dto.RecipientEmail);
            var userExists = recipient != null;
            var invitationUrl = _frontendUrlBuilder.BuildPantryInvitationUrl(user.Id);

            var result = await _emailService.SendSharedPantryInvitationAsync(
                senderName: user.UserName ?? "Domownik",
                recipientEmail: dto.RecipientEmail,
                pantryName: dto.PantryName,
                invitationUrl: invitationUrl,
                userExists: userExists,
                languageCode: recipient?.Language ?? user.Language);

            return result.IsSuccess
                ? ServiceResult<bool>.Success(true)
                : ServiceResult<bool>.Failure(result.Error);
        }

        public async Task<ServiceResult<bool>> SendContactMessageAsync(
            Guid userId,
            ContactMessageDto dto,
            CancellationToken ct = default)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
            {
                return ServiceResult<bool>.NotFound("User.NotFound", "Nie znaleziono użytkownika.");
            }

            var verifiedCallerEmail = user.EmailConfirmed && !string.IsNullOrWhiteSpace(user.Email)
                ? user.Email.Trim()
                : null;

            var result = await _emailService.SendContactMessageToAdminAsync(dto, verifiedCallerEmail, user.Language);
            return result.IsSuccess
                ? ServiceResult<bool>.Success(true)
                : ServiceResult<bool>.Failure(result.Error);
        }

        public async Task<ServiceResult<bool>> RequestEmailChangeAsync(
            Guid userId,
            RequestEmailChangeDto dto,
            CancellationToken ct = default)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
            {
                return ServiceResult<bool>.NotFound("User.NotFound", "Nie znaleziono użytkownika.");
            }

            if (!await _userManager.HasPasswordAsync(user))
            {
                return ServiceResult<bool>.Validation(
                    "Profile.EmailChangeRequiresPassword",
                    "Zmiana adresu e-mail nie jest dostępna dla kont powiązanych wyłącznie z Google.");
            }

            if (!await _userManager.CheckPasswordAsync(user, dto.CurrentPassword))
            {
                return ServiceResult<bool>.Validation(
                    "Profile.InvalidCurrentPassword",
                    "Podane aktualne hasło jest nieprawidłowe.");
            }

            var cleanNewEmail = dto.NewEmail.Trim().ToLowerInvariant();
            if (string.Equals(user.Email, cleanNewEmail, StringComparison.OrdinalIgnoreCase))
            {
                return ServiceResult<bool>.Validation(
                    "Profile.SameEmail",
                    "Nowy adres e-mail musi być inny niż obecny.");
            }

            var existingUser = await _userManager.FindByEmailAsync(cleanNewEmail);
            if (existingUser != null && existingUser.Id != user.Id)
            {
                return ServiceResult<bool>.Failure(AuthErrors.UserAlreadyExists());
            }

            var token = await _userManager.GenerateChangeEmailTokenAsync(user, cleanNewEmail);
            var confirmUrl = _frontendUrlBuilder.BuildEmailChangeConfirmUrl(user.Id, cleanNewEmail, token);

            var emailResult = await _emailService.SendEmailChangeConfirmationAsync(
                cleanNewEmail,
                user.UserName,
                confirmUrl,
                user.Language);

            return emailResult.IsSuccess
                ? ServiceResult<bool>.Success(true)
                : ServiceResult<bool>.Failure(emailResult.Error);
        }

        public async Task<ServiceResult<bool>> ConfirmEmailChangeAsync(
            ConfirmEmailChangeDto dto,
            CancellationToken ct = default)
        {
            if (dto.UserId == Guid.Empty)
            {
                return ServiceResult<bool>.Validation("Profile.EmailChangeFailed", "Nieprawidłowy link potwierdzający.");
            }

            var user = await _userManager.FindByIdAsync(dto.UserId.ToString());
            if (user == null)
            {
                return ServiceResult<bool>.Validation("Profile.EmailChangeFailed", "Nieprawidłowy lub wygasły link potwierdzający.");
            }

            var oldEmail = user.Email;
            var cleanNewEmail = dto.NewEmail.Trim().ToLowerInvariant();

            // ChangeEmailAsync verifies the token BEFORE validating duplicate email, preventing unauthenticated email enumeration.
            var changeResult = await _userManager.ChangeEmailAsync(user, cleanNewEmail, dto.Token);
            if (!changeResult.Succeeded)
            {
                if (changeResult.Errors.Any(e => string.Equals(e.Code, "DuplicateEmail", StringComparison.OrdinalIgnoreCase)))
                {
                    return ServiceResult<bool>.Failure(AuthErrors.UserAlreadyExists());
                }

                return ServiceResult<bool>.Validation(
                    "Profile.EmailChangeFailed",
                    "Link potwierdzający wygasł lub jest nieprawidłowy.");
            }

            if (string.Equals(user.UserName, oldEmail, StringComparison.OrdinalIgnoreCase))
            {
                await _userManager.SetUserNameAsync(user, cleanNewEmail);
            }

            await UserSessionRevoker.RevokeActiveRefreshTokensAndRotateStampAsync(
                _dbContext,
                _userManager,
                _timeProvider,
                user,
                ct);

            _logger.LogInformation("Zmieniono adres e-mail użytkownika {UserId}.", user.Id);
            return ServiceResult<bool>.Success(true);
        }

        public async Task<ServiceResult<bool>> SetPasswordAsync(
            Guid userId,
            SetPasswordDto dto,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(dto.NewPassword))
            {
                return ServiceResult<bool>.Validation("Profile.PasswordRequired", "Nowe hasło jest wymagane.");
            }

            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
            {
                return ServiceResult<bool>.NotFound("User.NotFound", "Nie znaleziono użytkownika.");
            }

            if (await _userManager.HasPasswordAsync(user))
            {
                return ServiceResult<bool>.Failure(
                    ServiceError.Conflict("Profile.PasswordAlreadySet", "Twoje konto ma już ustawione hasło."));
            }

            var passwordErrors = new List<string>();
            foreach (var validator in _userManager.PasswordValidators)
            {
                var validation = await validator.ValidateAsync(_userManager, user, dto.NewPassword);
                if (!validation.Succeeded)
                {
                    passwordErrors.AddRange(validation.Errors.Select(e => e.Description));
                }
            }

            if (passwordErrors.Count > 0)
            {
                return ServiceResult<bool>.Validation("Profile.InvalidPassword", string.Join(" ", passwordErrors));
            }

            user.PasswordHash = _userManager.PasswordHasher.HashPassword(user, dto.NewPassword);
            var updateResult = await _userManager.UpdateAsync(user);
            if (!updateResult.Succeeded)
            {
                var details = string.Join(" ", updateResult.Errors.Select(e => e.Description));
                return ServiceResult<bool>.Validation("Profile.InvalidPassword", details);
            }

            _logger.LogInformation("Użytkownik {UserId} ustawił hasło lokalne w profilu.", user.Id);
            return ServiceResult<bool>.Success(true);
        }

        private async Task<ServiceError?> ValidateAndApplyUsernameAsync(ApplicationUser user, string? username)
        {
            if (string.IsNullOrWhiteSpace(username) || username.Trim() == user.UserName)
            {
                return null;
            }

            user.UserName = username.Trim();
            await _userManager.UpdateNormalizedUserNameAsync(user);

            var validationErrors = new List<string>();
            foreach (var validator in _userManager.UserValidators)
            {
                var validation = await validator.ValidateAsync(_userManager, user);
                if (!validation.Succeeded)
                {
                    validationErrors.AddRange(validation.Errors.Select(e => e.Description));
                }
            }

            return validationErrors.Count > 0
                ? ServiceError.Validation(
                    "Profile.UsernameUpdateFailed",
                    $"Błąd zmiany nazwy: {string.Join(", ", validationErrors)}")
                : null;
        }

        private async Task<ServiceResult<string>> ValidateAndUploadAvatarAsync(UploadedFile avatar, CancellationToken ct)
        {
            var (validatedAvatar, avatarError) = await RasterImageValidator.ReadAndValidateAsync(avatar, ct);
            if (validatedAvatar is null)
            {
                return ServiceResult<string>.Failure(
                    RasterImageValidator.MapValidationError(
                        avatarError,
                        empty: ("Profile.AvatarEmpty", "Przesłany plik awatara jest pusty."),
                        tooLarge: ("Profile.AvatarTooLarge", "Zdjęcie profilowe może mieć maksymalnie 5 MB."),
                        invalidType: ("Profile.InvalidAvatarType", "Dozwolone są wyłącznie obrazy JPEG, PNG lub WebP.")));
            }

            await using var avatarStream = new MemoryStream(validatedAvatar.Bytes);
            var newAvatarUrl = await _fileStorageService.SaveStreamAsync(
                avatarStream,
                validatedAvatar.ContentType,
                $"avatar{validatedAvatar.Extension}",
                "avatars",
                ct);

            if (string.IsNullOrWhiteSpace(newAvatarUrl))
            {
                return ServiceResult<string>.Failure(
                    ServiceError.External("Storage.UploadFailed", "Nie udało się zapisać przesłanego zdjęcia profilowego."));
            }

            return ServiceResult<string>.Success(newAvatarUrl);
        }
    }
}
