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

        public ProfileService(
            UserManager<ApplicationUser> userManager,
            IFileStorageService fileStorageService,
            IEmailService emailService,
            ILocalizationService localizationService,
            ILogger<ProfileService> logger,
            GranaryDbContext dbContext,
            IFrontendUrlBuilder frontendUrlBuilder)
        {
            _userManager = userManager;
            _fileStorageService = fileStorageService;
            _emailService = emailService;
            _localizationService = localizationService;
            _logger = logger;
            _dbContext = dbContext;
            _frontendUrlBuilder = frontendUrlBuilder;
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
                DietId = user.DietId,
                Diet = dietDto
            });
        }

        public async Task<ServiceResult<UpdateProfileResponseDto>> UpdateProfileAsync(
            Guid userId,
            UpdateProfileCommand command,
            CancellationToken ct = default)
        {
            var result = await UpdateUserProfileCoreAsync(
                userId,
                new ProfilePatch(
                    Username: command.Username,
                    Diet: command.Diet,
                    Avatar: command.Avatar),
                ct);

            if (result.IsFailure)
            {
                return ServiceResult<UpdateProfileResponseDto>.Failure(result.Error);
            }

            _logger.LogInformation("Zaktualizowano profil użytkownika {UserId}", userId);
            return ServiceResult<UpdateProfileResponseDto>.Success(
                new UpdateProfileResponseDto(result.Data.AvatarUrl, result.Data.UserName));
        }

        public async Task<ServiceResult<bool>> UpdateDarkModeAsync(
            Guid userId,
            bool darkMode,
            CancellationToken ct = default)
        {
            var result = await UpdateUserProfileCoreAsync(
                userId,
                new ProfilePatch(DarkMode: darkMode),
                ct);

            return result.IsSuccess
                ? ServiceResult<bool>.Success(true)
                : ServiceResult<bool>.Failure(result.Error);
        }

        public async Task<ServiceResult<bool>> UpdateLanguageAsync(
            Guid userId,
            string language,
            CancellationToken ct = default)
        {
            var result = await UpdateUserProfileCoreAsync(
                userId,
                new ProfilePatch(Language: language ?? string.Empty),
                ct);

            return result.IsSuccess
                ? ServiceResult<bool>.Success(true)
                : ServiceResult<bool>.Failure(result.Error);
        }

        public async Task<ServiceResult<bool>> UpdateDietaryPreferenceAsync(
            Guid userId,
            Guid? dietId,
            CancellationToken ct = default)
        {
            var result = await UpdateUserProfileCoreAsync(
                userId,
                new ProfilePatch(Diet: OptionalDietPatch.Set(dietId)),
                ct);

            return result.IsSuccess
                ? ServiceResult<bool>.Success(true)
                : ServiceResult<bool>.Failure(result.Error);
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
                userExists: userExists);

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

            var result = await _emailService.SendContactMessageToAdminAsync(dto, verifiedCallerEmail);
            return result.IsSuccess
                ? ServiceResult<bool>.Success(true)
                : ServiceResult<bool>.Failure(result.Error);
        }

        private async Task<ServiceResult<ApplicationUser>> UpdateUserProfileCoreAsync(
            Guid userId,
            ProfilePatch patch,
            CancellationToken ct)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user == null)
            {
                return ServiceResult<ApplicationUser>.NotFound("User.NotFound", "Nie znaleziono użytkownika.");
            }

            if (patch.Avatar is { Length: 0 })
            {
                return ServiceResult<ApplicationUser>.Validation("Profile.AvatarEmpty", "Przesłany plik awatara jest pusty.");
            }

            string? resolvedLanguageCode = null;
            if (patch.Language is not null)
            {
                if (string.IsNullOrWhiteSpace(patch.Language))
                {
                    return ServiceResult<ApplicationUser>.Validation("Profile.LanguageRequired", "Kod języka jest wymagany.");
                }

                var matchedLang = await _localizationService.TryResolveActiveLanguageAsync(patch.Language, ct);
                if (matchedLang is null)
                {
                    return ServiceResult<ApplicationUser>.Validation(
                        "Profile.UnsupportedLanguage",
                        "Wybrany język nie jest obsługiwany lub jest nieaktywny.");
                }

                resolvedLanguageCode = matchedLang.Code;
            }

            if (patch.Diet is { IsSpecified: true, DietId: { } targetDietId })
            {
                var dietExists = await _dbContext.Diets.AnyAsync(d => d.Id == targetDietId, ct);
                if (!dietExists)
                {
                    return ServiceResult<ApplicationUser>.NotFound("Diet.NotFound", "Wybrana dieta nie istnieje w słowniku.");
                }
            }

            // Validate username in memory BEFORE uploading avatar or persisting anything to PostgreSQL
            if (!string.IsNullOrWhiteSpace(patch.Username) && patch.Username.Trim() != user.UserName)
            {
                user.UserName = patch.Username.Trim();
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

                if (validationErrors.Count > 0)
                {
                    return ServiceResult<ApplicationUser>.Validation(
                        "Profile.UsernameUpdateFailed",
                        $"Błąd zmiany nazwy: {string.Join(", ", validationErrors)}");
                }
            }

            string? previousAvatarUrl = null;
            string? newAvatarUrl = null;
            if (patch.Avatar is not null)
            {
                var (validatedAvatar, avatarError) = await RasterImageValidator.ReadAndValidateAsync(patch.Avatar, ct);
                if (validatedAvatar is null)
                {
                    return ServiceResult<ApplicationUser>.Failure(
                        RasterImageValidator.MapValidationError(
                            avatarError,
                            empty: ("Profile.AvatarEmpty", "Przesłany plik awatara jest pusty."),
                            tooLarge: ("Profile.AvatarTooLarge", "Zdjęcie profilowe może mieć maksymalnie 5 MB."),
                            invalidType: ("Profile.InvalidAvatarType", "Dozwolone są wyłącznie obrazy JPEG, PNG lub WebP.")));
                }

                previousAvatarUrl = user.AvatarUrl;
                await using var avatarStream = new MemoryStream(validatedAvatar.Bytes);
                newAvatarUrl = await _fileStorageService.SaveStreamAsync(
                    avatarStream,
                    validatedAvatar.ContentType,
                    $"avatar{validatedAvatar.Extension}",
                    "avatars",
                    ct);

                if (string.IsNullOrWhiteSpace(newAvatarUrl))
                {
                    return ServiceResult<ApplicationUser>.Failure(
                        ServiceError.External("Storage.UploadFailed", "Nie udało się zapisać przesłanego zdjęcia profilowego."));
                }

                user.AvatarUrl = newAvatarUrl;
            }

            if (patch.DarkMode.HasValue)
            {
                user.DarkMode = patch.DarkMode.Value;
            }

            if (resolvedLanguageCode is not null)
            {
                user.Language = resolvedLanguageCode;
            }

            if (patch.Diet.IsSpecified)
            {
                user.DietId = patch.Diet.DietId;
            }

            var updateResult = await _userManager.UpdateAsync(user);
            if (!updateResult.Succeeded)
            {
                if (!string.IsNullOrWhiteSpace(newAvatarUrl))
                {
                    await _fileStorageService.DeleteFileAsync(newAvatarUrl, ct);
                }

                return ServiceResult<ApplicationUser>.Failure(CommonErrors.UpdateFailed("Profile", userId));
            }

            if (newAvatarUrl is not null && _fileStorageService.IsManagedUrl(previousAvatarUrl))
            {
                await _fileStorageService.DeleteFileAsync(previousAvatarUrl, ct);
            }

            return ServiceResult<ApplicationUser>.Success(user);
        }

        private sealed record ProfilePatch(
            string? Username = null,
            bool? DarkMode = null,
            string? Language = null,
            OptionalDietPatch Diet = default,
            UploadedFile? Avatar = null);
    }
}
