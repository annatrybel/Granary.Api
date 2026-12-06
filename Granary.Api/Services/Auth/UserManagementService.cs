using Granary.Api.Extensions;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto;
using Granary.Api.Models.Dto.Users;
using Granary.Api.Services.Email;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Results;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Auth
{
    public class UserManagementService : IUserManagementService
    {
        private readonly GranaryDbContext _context;
        private readonly ILogger<UserManagementService> _logger;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly RoleManager<IdentityRole<Guid>> _roleManager;
        private readonly IEmailService _emailService;
        private readonly IFrontendUrlBuilder _frontendUrlBuilder;
        private readonly TimeProvider _timeProvider;

        private const string ObjectName = "User";

        public UserManagementService(
            GranaryDbContext context,
            ILogger<UserManagementService> logger,
            UserManager<ApplicationUser> userManager,
            RoleManager<IdentityRole<Guid>> roleManager,
            IEmailService emailService,
            IFrontendUrlBuilder frontendUrlBuilder,
            TimeProvider timeProvider)
        {
            _context = context;
            _logger = logger;
            _userManager = userManager;
            _roleManager = roleManager;
            _emailService = emailService;
            _frontendUrlBuilder = frontendUrlBuilder;
            _timeProvider = timeProvider;
        }

        public async Task<ServiceResult<List<IdentityRole<Guid>>>> GetAllRolesAsync()
        {
            try
            {
                var roles = await _roleManager.Roles.AsNoTracking().ToListAsync();
                return ServiceResult<List<IdentityRole<Guid>>>.Success(roles);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Wystąpił błąd podczas pobierania ról.");
                return ServiceResult<List<IdentityRole<Guid>>>.Failure(CommonErrors.FetchFailed("Roles"));
            }
        }

        public async Task<ServiceResult<PagedResult<UserDto>>> GetAllUsersAsync(PagedQueryDto query)
        {
            try
            {
                var page = query.Page < 1 ? 1 : query.Page;
                var pageSize = query.PageSize < 1 ? 10 : query.PageSize;
                var now = _timeProvider.GetUtcNow();

                var filteredUsers = _context.Users.AsNoTracking();
                if (!string.IsNullOrWhiteSpace(query.Search))
                {
                    var pattern = query.Search.Trim().ToContainsPattern();
                    filteredUsers = filteredUsers.Where(u =>
                        EF.Functions.ILike(u.UserName!, pattern, @"\") ||
                        EF.Functions.ILike(u.Email!, pattern, @"\"));
                }

                var usersQuery =
                    from u in filteredUsers
                    join ur in _context.UserRoles on u.Id equals ur.UserId into userRoles
                    from ur in userRoles.DefaultIfEmpty()
                    join r in _context.Roles on ur.RoleId equals r.Id into roles
                    from r in roles.DefaultIfEmpty()
                    select new UserDto
                    {
                        UserId = u.Id.ToString(),
                        UserName = u.UserName ?? string.Empty,
                        Email = u.Email ?? string.Empty,
                        AvatarUrl = u.AvatarUrl,
                        RoleId = r == null ? string.Empty : r.Id.ToString(),
                        RoleName = r == null ? string.Empty : r.Name ?? string.Empty,
                        EmailConfirmed = u.EmailConfirmed,
                        IsLocked = u.LockoutEnabled && u.LockoutEnd != null && u.LockoutEnd > now
                    };

                var descending = string.Equals(query.SortDirection, "desc", StringComparison.OrdinalIgnoreCase);
                var ordered = (query.SortBy?.Trim().ToLowerInvariant()) switch
                {
                    "email" => descending ? usersQuery.OrderByDescending(u => u.Email) : usersQuery.OrderBy(u => u.Email),
                    "rolename" or "role" => descending ? usersQuery.OrderByDescending(u => u.RoleName) : usersQuery.OrderBy(u => u.RoleName),
                    "islocked" => descending ? usersQuery.OrderByDescending(u => u.IsLocked) : usersQuery.OrderBy(u => u.IsLocked),
                    _ => descending ? usersQuery.OrderByDescending(u => u.UserName) : usersQuery.OrderBy(u => u.UserName)
                };

                var totalCount = await usersQuery.CountAsync();
                var pagedItems = await ordered
                    .ThenBy(u => u.UserId)
                    .Skip((page - 1) * pageSize)
                    .Take(pageSize)
                    .ToListAsync();

                return ServiceResult<PagedResult<UserDto>>.Success(new PagedResult<UserDto>
                {
                    Items = pagedItems,
                    TotalCount = totalCount,
                    Page = page,
                    PageSize = pageSize
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd pobierania listy użytkowników.");
                return ServiceResult<PagedResult<UserDto>>.Failure(CommonErrors.DataProcessingError("Błąd pobierania listy użytkowników."));
            }
        }

        public async Task<ServiceResult> LockUser(string userId, ActorContext actor)
        {
            try
            {
                if (Guid.TryParse(userId, out var targetGuid) && targetGuid == actor.UserId)
                {
                    return ServiceResult.Failure(UserManagementErrors.CannotLockSelf());
                }

                var user = await _userManager.FindByIdAsync(userId);
                if (user == null)
                    return ServiceResult.Failure(CommonErrors.NotFound(ObjectName, userId));

                await _userManager.SetLockoutEnabledAsync(user, true);
                await _userManager.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue);
                await RevokeActiveSessionsAndStampAsync(user);

                _logger.LogInformation("Użytkownik {UserId} został zablokowany, a jego sesje zerwane.", userId);
                return ServiceResult.Success();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd blokowania konta użytkownika {UserId}", userId);
                return ServiceResult.Failure(CommonErrors.UpdateFailed(ObjectName, userId, "Błąd blokowania konta."));
            }
        }

        public async Task<ServiceResult> UnlockUser(string userId)
        {
            try
            {
                var user = await _userManager.FindByIdAsync(userId);
                if (user == null)
                    return ServiceResult.Failure(CommonErrors.NotFound(ObjectName, userId));

                await _userManager.SetLockoutEndDateAsync(user, null);

                _logger.LogInformation("Użytkownik {UserId} został odblokowany.", userId);
                return ServiceResult.Success();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd odblokowywania użytkownika {UserId}", userId);
                return ServiceResult.Failure(CommonErrors.UpdateFailed(ObjectName, userId, "Błąd odblokowania konta."));
            }
        }

        public async Task<ServiceResult<UserDto>> CreateUser(UserDto user, ActorContext actor)
        {
            if (string.IsNullOrWhiteSpace(user.Email))
            {
                return ServiceResult<UserDto>.Failure(AuthErrors.EmailRequired());
            }

            if (!Guid.TryParse(user.RoleId, out var roleGuid))
            {
                return ServiceResult<UserDto>.Validation("UserMgmt.InvalidRoleId", "Nieprawidłowy identyfikator roli.");
            }

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var existingUserByEmail = await _userManager.FindByEmailAsync(user.Email.Trim().ToLowerInvariant());
                if (existingUserByEmail != null)
                    return ServiceResult<UserDto>.Failure(AuthErrors.UserAlreadyExists());

                var role = await _context.Roles.FindAsync(roleGuid);
                if (role == null || string.IsNullOrEmpty(role.Name))
                    return ServiceResult<UserDto>.Failure(UserManagementErrors.RoleNotFound(user.RoleId));

                bool isRoleAdmin = string.Equals(role.Name, "Administrator", StringComparison.OrdinalIgnoreCase);

                if (isRoleAdmin && !actor.IsAdmin)
                {
                    _logger.LogWarning("Użytkownik bez uprawnień próbował utworzyć admina.");
                    return ServiceResult<UserDto>.Failure(UserManagementErrors.CannotCreateAdminWithoutPrivileges());
                }

                var newUser = new ApplicationUser
                {
                    Email = user.Email.Trim().ToLowerInvariant(),
                    UserName = string.IsNullOrWhiteSpace(user.UserName) ? user.Email.Split('@')[0] : user.UserName.Trim(),
                    EmailConfirmed = false,
                    CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
                };

                var createResult = await _userManager.CreateAsync(newUser);
                if (!createResult.Succeeded)
                {
                    return ServiceResult<UserDto>.Failure(
                        MapIdentityFailure(createResult, UserManagementErrors.CreateFailed));
                }

                var roleResult = await _userManager.AddToRoleAsync(newUser, role.Name);
                if (!roleResult.Succeeded)
                {
                    var errors = string.Join(", ", roleResult.Errors.Select(e => e.Description));
                    return ServiceResult<UserDto>.Failure(UserManagementErrors.UpdateFailed("Nie udało się przypisać roli: " + errors));
                }

                var token = await _userManager.GeneratePasswordResetTokenAsync(newUser);
                var setupUrl = _frontendUrlBuilder.BuildAccountSetupUrl(
                    token,
                    newUser.Email!,
                    isAdmin: isRoleAdmin
                );

                var emailResult = await _emailService.SendAccountSetupAsync(
                    newUser.Email!,
                    newUser.UserName ?? newUser.Email!,
                    setupUrl,
                    newUser.Language);
                if (!emailResult.IsSuccess)
                {
                    return ServiceResult<UserDto>.Failure(emailResult.Error with
                    {
                        Description = "Nie udało się wysłać e-maila z linkiem. Konto nie zostało utworzone."
                    });
                }

                await transaction.CommitAsync();

                user.UserId = newUser.Id.ToString();
                user.EmailConfirmed = false;
                return ServiceResult<UserDto>.Success(user);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd podczas tworzenia użytkownika {Email}", user.Email);
                return ServiceResult<UserDto>.Failure(CommonErrors.InternalServerError("Błąd zapisu nowego użytkownika."));
            }
        }

        public async Task<ServiceResult> UpdateUser(UserDto model)
        {
            if (string.IsNullOrWhiteSpace(model.Email))
            {
                return ServiceResult.Failure(AuthErrors.EmailRequired());
            }

            if (!Guid.TryParse(model.RoleId, out var roleGuid))
            {
                return ServiceResult.Validation("UserMgmt.InvalidRoleId", "Nieprawidłowy identyfikator roli.");
            }

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var user = await _userManager.FindByIdAsync(model.UserId);
                if (user == null)
                    return ServiceResult.Failure(CommonErrors.NotFound(ObjectName, model.UserId));

                var role = await _context.Roles.FindAsync(roleGuid);
                if (role == null)
                    return ServiceResult.Failure(UserManagementErrors.RoleNotFound(model.RoleId));

                var cleanEmail = model.Email.Trim().ToLowerInvariant();
                if (!string.Equals(user.Email, cleanEmail, StringComparison.OrdinalIgnoreCase))
                {
                    var existingUserWithNewEmail = await _userManager.FindByEmailAsync(cleanEmail);
                    if (existingUserWithNewEmail != null && existingUserWithNewEmail.Id != user.Id)
                    {
                        return ServiceResult.Failure(AuthErrors.UserAlreadyExists());
                    }
                    user.Email = cleanEmail;
                }

                user.UserName = model.UserName?.Trim() ?? user.UserName;

                var updateResult = await _userManager.UpdateAsync(user);
                if (!updateResult.Succeeded)
                {
                    return ServiceResult.Failure(
                        MapIdentityFailure(updateResult, UserManagementErrors.UpdateFailed));
                }

                var currentRoles = await _userManager.GetRolesAsync(user);
                if (!currentRoles.Contains(role.Name!))
                {
                    if (currentRoles.Count > 0)
                    {
                        await _userManager.RemoveFromRolesAsync(user, currentRoles);
                    }
                    await _userManager.AddToRoleAsync(user, role.Name!);
                    await RevokeActiveSessionsAndStampAsync(user);
                }

                await transaction.CommitAsync();
                return ServiceResult.Success();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd aktualizacji użytkownika {UserId}", model.UserId);
                return ServiceResult.Failure(CommonErrors.UpdateFailed(ObjectName, model.UserId));
            }
        }

        private static ServiceError MapIdentityFailure(
            IdentityResult result,
            Func<string, ServiceError> fallbackFactory)
        {
            foreach (var error in result.Errors)
            {
                if (string.Equals(error.Code, "DuplicateUserName", StringComparison.OrdinalIgnoreCase))
                {
                    return AuthErrors.UsernameTaken();
                }

                if (string.Equals(error.Code, "InvalidUserName", StringComparison.OrdinalIgnoreCase))
                {
                    return AuthErrors.InvalidUsername(error.Description);
                }

                if (string.Equals(error.Code, "DuplicateEmail", StringComparison.OrdinalIgnoreCase))
                {
                    return AuthErrors.UserAlreadyExists();
                }
            }

            var details = string.Join(", ", result.Errors.Select(e => e.Description));
            return fallbackFactory(details);
        }

        private Task RevokeActiveSessionsAndStampAsync(ApplicationUser user)
            => UserSessionRevoker.RevokeActiveRefreshTokensAndRotateStampAsync(
                _context,
                _userManager,
                _timeProvider,
                user);

        public async Task<ServiceResult<UserDto>> GetUserById(string userId)
        {
            if (!Guid.TryParse(userId, out var userGuid))
            {
                return ServiceResult<UserDto>.Validation("UserMgmt.InvalidUserId", "Nieprawidłowy identyfikator użytkownika.");
            }

            try
            {
                var now = _timeProvider.GetUtcNow();
                var userDto = await (
                    from u in _context.Users.AsNoTracking()
                    where u.Id == userGuid
                    join ur in _context.UserRoles on u.Id equals ur.UserId into urGroup
                    from ur in urGroup.DefaultIfEmpty()
                    join r in _context.Roles on ur.RoleId equals r.Id into rGroup
                    from r in rGroup.DefaultIfEmpty()
                    select new UserDto
                    {
                        UserId = u.Id.ToString(),
                        UserName = u.UserName ?? string.Empty,
                        Email = u.Email ?? string.Empty,
                        RoleId = r != null ? r.Id.ToString() : string.Empty,
                        RoleName = r != null ? r.Name ?? string.Empty : string.Empty,
                        EmailConfirmed = u.EmailConfirmed,
                        IsLocked = u.LockoutEnabled && u.LockoutEnd != null && u.LockoutEnd > now
                    }
                ).FirstOrDefaultAsync();

                if (userDto == null)
                    return ServiceResult<UserDto>.Failure(CommonErrors.NotFound(ObjectName, userId));

                return ServiceResult<UserDto>.Success(userDto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd pobierania użytkownika {UserId}", userId);
                return ServiceResult<UserDto>.Failure(CommonErrors.FetchFailed(ObjectName));
            }
        }

        public async Task<ServiceResult> ResendSetupLinkAsync(string userId)
        {
            if (!Guid.TryParse(userId, out var userGuid))
            {
                return ServiceResult.Validation("UserMgmt.InvalidUserId", "Nieprawidłowy identyfikator użytkownika.");
            }

            try
            {
                var user = await _userManager.FindByIdAsync(userId);
                if (user == null)
                {
                    return ServiceResult.Failure(CommonErrors.NotFound(ObjectName, userId));
                }

                if (user.EmailConfirmed)
                {
                    return ServiceResult.Failure(CommonErrors.Conflict(ObjectName, "To konto zostało już aktywowane. Użytkownik posiada aktywne hasło."));
                }

                var roles = await _userManager.GetRolesAsync(user);
                bool isRoleAdmin = roles.Contains("Administrator", StringComparer.OrdinalIgnoreCase);

                var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                var setupUrl = _frontendUrlBuilder.BuildAccountSetupUrl(
                    token,
                    user.Email!,
                    isAdmin: isRoleAdmin
                );

                var emailResult = await _emailService.SendAccountSetupAsync(
                    user.Email!,
                    user.UserName ?? user.Email!,
                    setupUrl,
                    user.Language
                );

                if (!emailResult.IsSuccess)
                {
                    return ServiceResult.Failure(emailResult.Error);
                }

                _logger.LogInformation("Wysłano ponownie link aktywacyjny dla użytkownika {Email}", user.Email);
                return ServiceResult.Success();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd ponownego wysyłania linku aktywacyjnego dla {UserId}", userId);
                return ServiceResult.Failure(CommonErrors.InternalServerError("Błąd podczas ponownego wysyłania linku."));
            }
        }
    }
}