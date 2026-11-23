using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Auth;

internal static class UserSessionRevoker
{
    public static async Task RevokeActiveRefreshTokensAndRotateStampAsync(
        GranaryDbContext context,
        UserManager<ApplicationUser> userManager,
        TimeProvider timeProvider,
        ApplicationUser user,
        CancellationToken ct = default)
    {
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var activeTokens = await context.RefreshTokens
            .Where(t => t.UserId == user.Id && !t.IsRevoked)
            .ToListAsync(ct);

        foreach (var token in activeTokens)
        {
            token.IsRevoked = true;
            token.RevokedDate = utcNow;
        }

        await context.SaveChangesAsync(ct);
        await userManager.UpdateSecurityStampAsync(user);
    }
}
