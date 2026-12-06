using Granary.Api.Models.Dto.Contact;
using Granary.Api.Models.Dto.Profile;
using Granary.Api.Services.Results;
using Granary.Api.Services.Storage;

namespace Granary.Api.Services.Profile
{
    public readonly record struct OptionalDietPatch(bool IsSpecified, Guid? DietId)
    {
        public static OptionalDietPatch Unchanged => new(false, null);
        public static OptionalDietPatch Set(Guid? dietId) => new(true, dietId);
    }

    public sealed record UpdateProfileCommand(
        string? Username,
        OptionalDietPatch Diet,
        UploadedFile? Avatar);

    public interface IProfileService
    {
        Task<ServiceResult<UserProfileDto>> GetProfileAsync(
            Guid userId,
            CancellationToken ct = default);

        Task<ServiceResult<UpdateProfileResponseDto>> UpdateProfileAsync(
            Guid userId,
            UpdateProfileCommand command,
            CancellationToken ct = default);

        Task<ServiceResult<bool>> UpdateDarkModeAsync(
            Guid userId,
            bool darkMode,
            CancellationToken ct = default);

        Task<ServiceResult<bool>> UpdateLanguageAsync(
            Guid userId,
            string language,
            CancellationToken ct = default);

        Task<ServiceResult<bool>> UpdateDietaryPreferenceAsync(
            Guid userId,
            Guid? dietId,
            CancellationToken ct = default);

        Task<ServiceResult<bool>> SendInvitationAsync(
            Guid userId,
            SendInvitationRequestDto dto,
            CancellationToken ct = default);

        Task<ServiceResult<bool>> SendContactMessageAsync(
            Guid userId,
            ContactMessageDto dto,
            CancellationToken ct = default);

        Task<ServiceResult<bool>> RequestEmailChangeAsync(
            Guid userId,
            RequestEmailChangeDto dto,
            CancellationToken ct = default);

        Task<ServiceResult<bool>> ConfirmEmailChangeAsync(
            ConfirmEmailChangeDto dto,
            CancellationToken ct = default);

        Task<ServiceResult<bool>> SetPasswordAsync(
            Guid userId,
            SetPasswordDto dto,
            CancellationToken ct = default);
    }
}
