using Granary.Api.Extensions;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto.Auth;
using Granary.Api.Models.Settings;
using Granary.Api.Services.Email;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Results;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace Granary.Api.Services.Auth
{
    public class AuthService : IAuthService
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ILogger<AuthService> _logger;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly IEmailService _emailService;
        private readonly IFrontendUrlBuilder _frontendUrlBuilder;
        private readonly JwtSettings _jwtSettings;
        private readonly GranaryDbContext _context;
        private readonly IAuthIdentifierRateLimiter _identifierRateLimiter;
        private readonly IRequestLanguageAccessor _requestLanguageAccessor;
        private readonly TimeProvider _timeProvider;

        public AuthService(
            UserManager<ApplicationUser> userManager,
            ILogger<AuthService> logger,
            SignInManager<ApplicationUser> signInManager,
            IEmailService emailService,
            IFrontendUrlBuilder frontendUrlBuilder,
            IOptions<JwtSettings> jwtOptions,
            GranaryDbContext context,
            IAuthIdentifierRateLimiter identifierRateLimiter,
            IRequestLanguageAccessor requestLanguageAccessor,
            TimeProvider timeProvider)
        {
            _userManager = userManager;
            _logger = logger;
            _signInManager = signInManager;
            _emailService = emailService;
            _frontendUrlBuilder = frontendUrlBuilder;
            _jwtSettings = jwtOptions.Value;
            _context = context;
            _identifierRateLimiter = identifierRateLimiter;
            _requestLanguageAccessor = requestLanguageAccessor;
            _timeProvider = timeProvider;
        }

        public async Task<ServiceResult> RegisterAsync(RegisterDto registerDto)
        {
            if (string.IsNullOrWhiteSpace(registerDto.Email))
            {
                return ServiceResult.Failure(AuthErrors.EmailRequired());
            }

            var cleanEmail = registerDto.Email.Trim().ToLowerInvariant();
            if (!_identifierRateLimiter.TryConsume($"register:{cleanEmail}"))
            {
                return ServiceResult.Failure(ServiceError.RateLimited(
                    "RateLimit.Exceeded",
                    "Przekroczono limit prób rejestracji dla tego adresu. Spróbuj ponownie za chwilę."));
            }

            var existingUser = await _userManager.FindByEmailAsync(cleanEmail);
            if (existingUser != null)
            {
                if (!existingUser.EmailConfirmed)
                {
                    existingUser.CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
                    await _userManager.UpdateAsync(existingUser);

                    var resendToken = await _userManager.GeneratePasswordResetTokenAsync(existingUser);
                    var resendUrl = _frontendUrlBuilder.BuildAccountSetupUrl(resendToken, existingUser.Email!, isAdmin: false);
              
                    await _emailService.SendAccountActivationEmailAsync(
                        existingUser.Email!,
                        existingUser.UserName,
                        resendUrl,
                        existingUser.Language);
                }
                return ServiceResult.Success();
            }

            var uniqueUsername = await GenerateUniqueUsernameAsync(cleanEmail);

            var preferredLanguage = _requestLanguageAccessor.CurrentCode;
            var newUser = new ApplicationUser
            {
                Email = cleanEmail,
                UserName = uniqueUsername,
                EmailConfirmed = false,
                Language = string.IsNullOrWhiteSpace(preferredLanguage) ? BackendResources.DefaultLanguageCode : preferredLanguage,
                SecurityStamp = Guid.NewGuid().ToString(),
                CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
            };

            var createResult = await _userManager.CreateAsync(newUser);
            if (!createResult.Succeeded)
            {
                var details = string.Join(", ", createResult.Errors.Select(e => e.Description));
                return ServiceResult.Failure(AuthErrors.UserCreationFailed(details));
            }

            await _userManager.AddToRoleAsync(newUser, "User");

            var token = await _userManager.GeneratePasswordResetTokenAsync(newUser);
            var setupUrl = _frontendUrlBuilder.BuildAccountSetupUrl(token, newUser.Email!, isAdmin: false);

            await _emailService.SendAccountActivationEmailAsync(
                newUser.Email!,
                newUser.UserName,
                setupUrl,
                newUser.Language);

            _logger.LogInformation("Zarejestrowano użytkownika {Email}. Wysłano maila powitalnego.", cleanEmail);
            return ServiceResult.Success();
        }

    
        public async Task<ServiceResult<LoginResponse>> Login(LoginDto loginDto)
        {
            var user = await FindByIdentifierAsync(loginDto.Identifier);
            if (user == null)
            {
                return ServiceResult<LoginResponse>.Failure(AuthErrors.InvalidCredentials());
            }

            if (!user.EmailConfirmed)
            {
                return ServiceResult<LoginResponse>.Validation("Auth.AccountNotConfirmed", "Twoje konto nie zostało jeszcze aktywowane. Sprawdź swoją skrzynkę e-mail.");
            }

            var result = await _signInManager.CheckPasswordSignInAsync(user, loginDto.Password, lockoutOnFailure: true);
            if (result.IsLockedOut)
            {
                return ServiceResult<LoginResponse>.Validation("Auth.AccountLocked", "Konto zostało tymczasowo zablokowane. Spróbuj za 15 minut.");
            }

            if (!result.Succeeded)
            {
                return ServiceResult<LoginResponse>.Failure(AuthErrors.InvalidCredentials());
            }

            var accessToken = await GenerateJwtTokenAsync(user, TimeSpan.FromMinutes(15));
            var refreshToken = await CreateAndSaveRefreshTokenAsync(user.Id, TimeSpan.FromDays(14));

            return ServiceResult<LoginResponse>.Success(new LoginResponse(accessToken, refreshToken));
        }

        public async Task<ServiceResult<LoginResponse>> AdminLogin(LoginDto loginDto)
        {
            var user = await FindByIdentifierAsync(loginDto.Identifier);
            if (user == null)
            {
                return ServiceResult<LoginResponse>.Failure(AuthErrors.InvalidCredentials());
            }

            var isAdmin = await _userManager.IsInRoleAsync(user, "Administrator");
            if (!isAdmin)
            {
                _logger.LogWarning("Odmowa dostępu do panelu administratora dla {Identifier}.", loginDto.Identifier);
                return ServiceResult<LoginResponse>.Failure(AuthErrors.InvalidCredentials());
            }

            if (!user.EmailConfirmed)
            {
                return ServiceResult<LoginResponse>.Validation("Auth.AccountNotConfirmed", "Konto administratora nie zostało aktywowane.");
            }

            var result = await _signInManager.CheckPasswordSignInAsync(user, loginDto.Password, lockoutOnFailure: true);
            if (result.IsLockedOut)
            {
                return ServiceResult<LoginResponse>.Validation("Auth.AccountLocked", "Konto administratora jest tymczasowo zablokowane. Spróbuj za 15 minut.");
            }

            if (!result.Succeeded)
            {
                return ServiceResult<LoginResponse>.Failure(AuthErrors.InvalidCredentials());
            }

            var accessToken = await GenerateJwtTokenAsync(user, TimeSpan.FromMinutes(15));
            var refreshToken = await CreateAndSaveRefreshTokenAsync(user.Id, TimeSpan.FromHours(4));

            _logger.LogInformation("Administrator {Email} zalogował się do panelu.", user.Email);
            return ServiceResult<LoginResponse>.Success(new LoginResponse(accessToken, refreshToken));
        }

        public async Task<ServiceResult<LoginResponse>> RefreshTokenAsync(RefreshTokenRequestDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.RefreshToken))
            {
                return ServiceResult<LoginResponse>.Validation("Auth.RefreshTokenRequired", "Brak tokena odświeżającego.");
            }

            var tokenHash = ComputeRefreshTokenHash(dto.RefreshToken.Trim());

            return await _context.ExecuteInTransactionAsync(async ct =>
            {
                var existingToken = await _context.RefreshTokens
                    .FromSqlInterpolated($"SELECT * FROM \"RefreshTokens\" WHERE \"Token\" = {tokenHash} FOR UPDATE")
                    .FirstOrDefaultAsync(ct);

                if (existingToken == null)
                {
                    return ServiceResult<LoginResponse>.Validation("Auth.InvalidRefreshToken", "Nieprawidłowy token odświeżający.");
                }

                var user = await _userManager.FindByIdAsync(existingToken.UserId.ToString());
                var now = _timeProvider.GetUtcNow();
                var utcNow = now.UtcDateTime;

                if (existingToken.IsRevoked)
                {
                    _logger.LogWarning("Wykryto próbę ponownego użycia unieważnionego Refresh Tokena! User ID: {UserId}. Unieważniam wszystkie sesje użytkownika.", existingToken.UserId);

                    if (user != null)
                    {
                        await RevokeAllUserSessionsAsync(user);
                    }
                    else
                    {
                        var allUserTokens = await _context.RefreshTokens
                            .Where(r => r.UserId == existingToken.UserId && !r.IsRevoked)
                            .ToListAsync(ct);

                        foreach (var t in allUserTokens)
                        {
                            t.IsRevoked = true;
                            t.RevokedDate = utcNow;
                        }
                        await _context.SaveChangesAsync(ct);
                    }

                    return ServiceResult<LoginResponse>.Validation("Auth.RefreshTokenReused", "Wykryto naruszenie bezpieczeństwa sesji. Zaloguj się ponownie.");
                }

                if (existingToken.ExpiryDate < utcNow)
                {
                    existingToken.IsRevoked = true;
                    existingToken.RevokedDate = utcNow;
                    await _context.SaveChangesAsync(ct);
                    return ServiceResult<LoginResponse>.Validation("Auth.RefreshTokenExpired", "Sesja wygasła. Zaloguj się ponownie.");
                }

                if (user == null || (user.LockoutEnd.HasValue && user.LockoutEnd > now))
                {
                    return ServiceResult<LoginResponse>.Validation("Auth.AccountLocked", "Konto użytkownika jest zablokowane.");
                }

                existingToken.IsRevoked = true;
                existingToken.RevokedDate = utcNow;

                var isAdmin = await _userManager.IsInRoleAsync(user, "Administrator");
                var refreshLifetime = isAdmin ? TimeSpan.FromHours(4) : TimeSpan.FromDays(14);

                var newAccessToken = await GenerateJwtTokenAsync(user, TimeSpan.FromMinutes(15));
                var newRefreshToken = await CreateAndSaveRefreshTokenAsync(user.Id, refreshLifetime);

                return ServiceResult<LoginResponse>.Success(new LoginResponse(newAccessToken, newRefreshToken));
            });
        }

        public async Task<ServiceResult> RevokeTokenAsync(RevokeTokenRequestDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.RefreshToken))
            {
                return ServiceResult.Success();
            }

            var tokenHash = ComputeRefreshTokenHash(dto.RefreshToken.Trim());
            var token = await _context.RefreshTokens.FirstOrDefaultAsync(r => r.Token == tokenHash);
            if (token is { IsRevoked: false })
            {
                token.IsRevoked = true;
                token.RevokedDate = _timeProvider.GetUtcNow().UtcDateTime;
                await _context.SaveChangesAsync();
            }
            return ServiceResult.Success();
        }

        public static string ComputeRefreshTokenHash(string rawToken)
            => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));

        private async Task<string> CreateAndSaveRefreshTokenAsync(Guid userId, TimeSpan lifetime)
        {
            var randomBytes = new byte[64];
            RandomNumberGenerator.Fill(randomBytes);
            var rawToken = Convert.ToBase64String(randomBytes);
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

            var refreshToken = new RefreshToken
            {
                Id = Guid.NewGuid(),
                Token = ComputeRefreshTokenHash(rawToken),
                UserId = userId,
                CreationDate = utcNow,
                ExpiryDate = utcNow.Add(lifetime),
                IsRevoked = false
            };

            _context.RefreshTokens.Add(refreshToken);
            await _context.SaveChangesAsync();

            return rawToken;
        }

        private Task RevokeAllUserSessionsAsync(ApplicationUser user)
            => UserSessionRevoker.RevokeActiveRefreshTokensAndRotateStampAsync(
                _context,
                _userManager,
                _timeProvider,
                user);

        private async Task<ApplicationUser?> FindByIdentifierAsync(string? identifier)
        {
            if (string.IsNullOrWhiteSpace(identifier)) return null;

            var clean = identifier.Trim();
            if (clean.Contains('@'))
            {
                return await _userManager.FindByEmailAsync(clean.ToLowerInvariant());
            }

            return await _userManager.FindByNameAsync(clean);
        }

        private async Task<string> GenerateJwtTokenAsync(ApplicationUser user, TimeSpan lifetime)
        {
            var userIdString = user.Id.ToString();

            List<Claim> claims =
            [
                new(JwtRegisteredClaimNames.Sub, userIdString),
                new(ClaimTypes.NameIdentifier, userIdString),
                new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new(JwtRegisteredClaimNames.UniqueName, user.UserName ?? string.Empty),
                new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
                new(ClaimTypes.Name, user.UserName ?? string.Empty),
                new(ClaimTypes.Email, user.Email ?? string.Empty),
                new("security_stamp", user.SecurityStamp ?? string.Empty)
            ];

            var userRoles = await _userManager.GetRolesAsync(user);
            foreach (var role in userRoles)
            {
                claims.Add(new(ClaimTypes.Role, role));
                claims.Add(new("role", role));
            }

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.Secret));
            var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
            var expires = _timeProvider.GetUtcNow().UtcDateTime.Add(lifetime);

            var token = new JwtSecurityToken(
                issuer: _jwtSettings.Issuer,
                audience: _jwtSettings.Audience,
                claims: claims,
                expires: expires,
                signingCredentials: creds
            );

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        public async Task<ServiceResult> ForgotPasswordAsync(ForgotPasswordDto forgotPasswordDto)
        {
            var resolvedOrigin = _frontendUrlBuilder.ResolveAllowedOrigin(forgotPasswordDto.FrontendOrigin);
            if (resolvedOrigin is null)
            {
                return ServiceResult.Validation("Auth.DisallowedOrigin", "Niedozwolony adres origin frontendu.");
            }

            var cleanEmail = forgotPasswordDto.Email?.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(cleanEmail)
                && !_identifierRateLimiter.TryConsume($"forgot:{cleanEmail}"))
            {
                return ServiceResult.Failure(ServiceError.RateLimited(
                    "RateLimit.Exceeded",
                    "Zbyt wiele próśb o reset hasła dla tego adresu. Spróbuj ponownie za chwilę."));
            }

            var user = await _userManager.FindByEmailAsync(forgotPasswordDto.Email ?? string.Empty);
            if (user == null) return ServiceResult.Success();

            if (!user.EmailConfirmed)
            {
                user.CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
                await _userManager.UpdateAsync(user);
            }

            var token = await _userManager.GeneratePasswordResetTokenAsync(user);
            var callbackUrl = _frontendUrlBuilder.BuildPasswordResetUrl(token, user.Email!, resolvedOrigin);

            if (!user.EmailConfirmed)
            {
                await _emailService.SendAccountActivationEmailAsync(
                    user.Email!,
                    user.UserName,
                    callbackUrl,
                    user.Language);
            }
            else
            {
                await _emailService.SendPasswordResetEmailAsync(
                    user.Email!,
                    user.UserName,
                    callbackUrl,
                    user.Language);
            }

            return ServiceResult.Success();
        }

        public async Task<ServiceResult> ResetPasswordAsync(ResetPasswordDto resetPasswordDto)
        {
            var user = await _userManager.FindByEmailAsync(resetPasswordDto.Email);
            if (user == null)
            {
                return ServiceResult.Failure(CommonErrors.BadRequest("Nieudana próba resetu hasła."));
            }

            if (!string.IsNullOrWhiteSpace(resetPasswordDto.Username))
            {
                var cleanUsername = resetPasswordDto.Username.Trim();
                if (!string.Equals(user.UserName, cleanUsername, StringComparison.OrdinalIgnoreCase))
                {
                    var userWithSameName = await _userManager.FindByNameAsync(cleanUsername);
                    if (userWithSameName != null && userWithSameName.Id != user.Id)
                    {
                        return ServiceResult.Failure(AuthErrors.UsernameTaken());
                    }

                    user.UserName = cleanUsername;
                }
            }

            var result = await _userManager.ResetPasswordAsync(user, resetPasswordDto.Token, resetPasswordDto.NewPassword);
            if (result.Succeeded)
            {
                if (!user.EmailConfirmed)
                {
                    user.EmailConfirmed = true;
                    await _userManager.UpdateAsync(user);
                }

                await RevokeAllUserSessionsAsync(user);
                _logger.LogInformation("Hasło i profil dla {Email} zostały pomyślnie zaktualizowane.", user.Email);
                return ServiceResult.Success();
            }

            var errorMessage = string.Join(", ", result.Errors.Select(e => e.Description));
            return ServiceResult.Validation("Auth.PasswordResetFailed", errorMessage);
        }

        public ServiceResult<ExternalChallengeCommand> BeginExternalLogin(
            string provider,
            string? returnUrl,
            Func<string, string> buildCallbackUrl)
        {
            var frontendOrigin = _frontendUrlBuilder.ResolveAllowedOrigin(returnUrl);
            if (frontendOrigin is null)
            {
                return ServiceResult<ExternalChallengeCommand>.Validation(
                    "Auth.DisallowedOrigin",
                    "Niedozwolony adres powrotny frontendu.");
            }

            var redirectUrl = buildCallbackUrl(frontendOrigin);
            var properties = _signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl);
            properties.Items["frontendOrigin"] = frontendOrigin;

            return ServiceResult<ExternalChallengeCommand>.Success(new ExternalChallengeCommand(provider, properties));
        }

        public async Task<ServiceResult<string>> CompleteExternalLoginAsync(string? returnUrl, string? remoteError)
        {
            var frontendOrigin = _frontendUrlBuilder.ResolveAllowedOrigin(returnUrl);
            if (frontendOrigin is null)
            {
                return ServiceResult<string>.Validation(
                    "Auth.DisallowedOrigin",
                    "Niedozwolony adres powrotny frontendu.");
            }

            if (remoteError != null)
            {
                return ServiceResult<string>.Success(
                    _frontendUrlBuilder.BuildExternalLoginErrorUrl(frontendOrigin, remoteError));
            }

            var loginResult = await HandleExternalLoginAsync();
            if (!loginResult.IsSuccess)
            {
                return ServiceResult<string>.Success(
                    _frontendUrlBuilder.BuildExternalLoginErrorUrl(frontendOrigin, loginResult.Error.Description));
            }

            return ServiceResult<string>.Success(
                _frontendUrlBuilder.BuildExternalLoginSuccessUrl(
                    frontendOrigin,
                    loginResult.Data.Token,
                    loginResult.Data.RefreshToken));
        }

        private async Task<ServiceResult<LoginResponse>> HandleExternalLoginAsync()
        {
            var info = await _signInManager.GetExternalLoginInfoAsync();
            if (info == null)
            {
                _logger.LogWarning("Brak informacji od zewnętrznego dostawcy OAuth.");
                return ServiceResult<LoginResponse>.Failure(AuthErrors.ExternalAuthFailed("Unknown"));
            }

            var signInResult = await _signInManager.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, isPersistent: false, bypassTwoFactor: true);

            if (signInResult.IsLockedOut)
            {
                return ServiceResult<LoginResponse>.Validation("Auth.AccountLocked", "Konto użytkownika jest zablokowane.");
            }

            if (signInResult.Succeeded)
            {
                var user = await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
                if (user is null)
                {
                    return ServiceResult<LoginResponse>.Failure(AuthErrors.ExternalAuthFailed(info.LoginProvider));
                }

                if (await _userManager.IsLockedOutAsync(user))
                {
                    return ServiceResult<LoginResponse>.Validation("Auth.AccountLocked", "Konto użytkownika jest zablokowane.");
                }

                var token = await GenerateJwtTokenAsync(user, TimeSpan.FromMinutes(15));
                var refreshToken = await CreateAndSaveRefreshTokenAsync(user.Id, TimeSpan.FromDays(14));
                return ServiceResult<LoginResponse>.Success(new LoginResponse(token, refreshToken));
            }
            else
            {
                var email = info.Principal.FindFirstValue(ClaimTypes.Email);
                if (string.IsNullOrEmpty(email))
                {
                    return ServiceResult<LoginResponse>.Failure(AuthErrors.EmailRequired());
                }

                var emailVerified = info.Principal.FindFirstValue("email_verified")
                    ?? info.Principal.FindFirstValue("urn:google:email_verified");
                if (!string.Equals(emailVerified, "true", StringComparison.OrdinalIgnoreCase))
                {
                    return ServiceResult<LoginResponse>.Validation(
                        "Auth.ExternalEmailUnverified",
                        "Adres e-mail u zewnętrznego dostawcy nie jest zweryfikowany.");
                }

                var cleanEmail = email.Trim().ToLowerInvariant();
                var user = await _userManager.FindByEmailAsync(cleanEmail);
                if (user == null)
                {
                    var uniqueUsername = await GenerateUniqueUsernameAsync(cleanEmail);
                    var preferredLanguage = _requestLanguageAccessor.CurrentCode;
                    user = new ApplicationUser
                    {
                        UserName = uniqueUsername,
                        Email = cleanEmail,
                        EmailConfirmed = true,
                        Language = string.IsNullOrWhiteSpace(preferredLanguage)
                            ? BackendResources.DefaultLanguageCode
                            : preferredLanguage,
                        SecurityStamp = Guid.NewGuid().ToString(),
                        CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
                    };

                    var createUserResult = await _userManager.CreateAsync(user);
                    if (!createUserResult.Succeeded)
                    {
                        return ServiceResult<LoginResponse>.Failure(AuthErrors.UserCreationFailed());
                    }

                    await _userManager.AddToRoleAsync(user, "User");
                }
                else
                {
                    if (await _userManager.IsLockedOutAsync(user))
                    {
                        return ServiceResult<LoginResponse>.Validation("Auth.AccountLocked", "Konto użytkownika jest zablokowane.");
                    }

                    if (!user.EmailConfirmed)
                    {
                        user.EmailConfirmed = true;
                        var updateResult = await _userManager.UpdateAsync(user);
                        if (!updateResult.Succeeded)
                        {
                            return ServiceResult<LoginResponse>.Failure(AuthErrors.AccountLinkingFailed());
                        }
                    }
                }

                var addLoginResult = await _userManager.AddLoginAsync(user, info);
                if (!addLoginResult.Succeeded)
                {
                    return ServiceResult<LoginResponse>.Failure(AuthErrors.AccountLinkingFailed());
                }

                var token = await GenerateJwtTokenAsync(user, TimeSpan.FromMinutes(15));
                var refreshToken = await CreateAndSaveRefreshTokenAsync(user.Id, TimeSpan.FromDays(14));
                return ServiceResult<LoginResponse>.Success(new LoginResponse(token, refreshToken));
            }
        }

        private async Task<string> GenerateUniqueUsernameAsync(string email)
        {
            var baseUsername = email.Split('@')[0];
            if (string.IsNullOrWhiteSpace(baseUsername))
            {
                baseUsername = "user";
            }

            var uniqueUsername = baseUsername;
            var counter = 1;
            while (await _userManager.FindByNameAsync(uniqueUsername) != null)
            {
                uniqueUsername = $"{baseUsername}{counter++}";
            }

            return uniqueUsername;
        }
    }
}
