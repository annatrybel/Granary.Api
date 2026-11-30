using Granary.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Auth;

public sealed record AccountCleanupSummary(int DeletedUnactivatedUsers, int DeletedRefreshTokens);

public interface IAccountCleanupService
{
    Task<AccountCleanupSummary> CleanupAsync(CancellationToken ct = default);
}

public sealed class AccountCleanupService : IAccountCleanupService
{
    public static readonly TimeSpan UnactivatedAccountRetention = TimeSpan.FromDays(7);
    public static readonly TimeSpan ExpiredRefreshTokenRetention = TimeSpan.FromDays(30);

    private readonly GranaryDbContext _context;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AccountCleanupService> _logger;

    public AccountCleanupService(
        GranaryDbContext context,
        TimeProvider timeProvider,
        ILogger<AccountCleanupService> logger)
    {
        _context = context;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<AccountCleanupSummary> CleanupAsync(CancellationToken ct = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var unactivatedCutoff = utcNow - UnactivatedAccountRetention;
        var refreshTokenCutoff = utcNow - ExpiredRefreshTokenRetention;

        var deletedUsers = await _context.Users
            .Where(u => !u.EmailConfirmed
                        && u.PasswordHash == null
                        && u.CreatedAtUtc < unactivatedCutoff)
            .ExecuteDeleteAsync(ct);

        var deletedTokens = await _context.RefreshTokens
            .Where(t => t.ExpiryDate < refreshTokenCutoff
                        || (t.IsRevoked && t.RevokedDate != null && t.RevokedDate < refreshTokenCutoff))
            .ExecuteDeleteAsync(ct);

        if (deletedUsers > 0 || deletedTokens > 0)
        {
            _logger.LogInformation(
                "Czyszczenie danych uwierzytelniania: usunięto {DeletedUsers} nieaktywowanych kont oraz {DeletedTokens} starych Refresh Tokenów.",
                deletedUsers,
                deletedTokens);
        }

        return new AccountCleanupSummary(deletedUsers, deletedTokens);
    }
}
