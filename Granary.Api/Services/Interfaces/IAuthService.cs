using Granary.Api.Models.Dto.Auth;
using Granary.Api.Services.Results;
using Microsoft.AspNetCore.Authentication;

namespace Granary.Api.Services.Interfaces
{
    public sealed record ExternalChallengeCommand(string Provider, AuthenticationProperties Properties);

    public interface IAuthService
    {
        Task<ServiceResult> RegisterAsync(RegisterDto registerDto);
        Task<ServiceResult> ConfirmEmailAsync(ConfirmEmailDto confirmEmailDto);
        Task<ServiceResult<LoginResponse>> Login(LoginDto loginDto);
        Task<ServiceResult<LoginResponse>> AdminLogin(LoginDto loginDto);
        Task<ServiceResult<LoginResponse>> RefreshTokenAsync(RefreshTokenRequestDto dto);
        Task<ServiceResult> RevokeTokenAsync(RevokeTokenRequestDto dto);
        Task<ServiceResult> ForgotPasswordAsync(ForgotPasswordDto forgotPasswordDto);
        Task<ServiceResult> ResetPasswordAsync(ResetPasswordDto resetPasswordDto);
        ServiceResult<ExternalChallengeCommand> BeginExternalLogin(string provider, string? returnUrl, Func<string, string> buildCallbackUrl);
        Task<ServiceResult<string>> CompleteExternalLoginAsync(string? returnUrl, string? remoteError);
        Task<ServiceResult> LogoutAsync(Guid userId);
    }
}