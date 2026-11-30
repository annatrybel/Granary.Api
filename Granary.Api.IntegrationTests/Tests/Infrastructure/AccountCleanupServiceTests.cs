using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Tests.Infrastructure;

public sealed class AccountCleanupServiceTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Czyszczenie usuwa wyłącznie nieaktywowane konta bez hasła starsze niż 7 dni, pozostawiając konta świeże, potwierdzone lub z ustawionym hasłem.
    /// </summary>
    [Fact]
    public async Task Cleanup_UnactivatedAccounts_DeletesOnlyStaleAccountsWithoutPassword()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero);
        Factory.TimeProvider.SetUtcNow(now);

        var (_, staleUnactivated) = await Data.CreateUserAsync(emailConfirmed: false);
        var (_, freshUnactivated) = await Data.CreateUserAsync(emailConfirmed: false);
        var (_, oldConfirmed) = await Data.CreateUserAsync(emailConfirmed: true);
        var oldUnconfirmedWithPassword = await Data.CreatePasswordUserAsync("KeepMe123!", emailConfirmed: false);

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
            await db.Users.Where(u => u.Id == staleUnactivated.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.CreatedAtUtc, now.UtcDateTime.AddDays(-8)));
            await db.Users.Where(u => u.Id == freshUnactivated.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.CreatedAtUtc, now.UtcDateTime.AddDays(-2)));
            await db.Users.Where(u => u.Id == oldConfirmed.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.CreatedAtUtc, now.UtcDateTime.AddDays(-30)));
            await db.Users.Where(u => u.Id == oldUnconfirmedWithPassword.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.CreatedAtUtc, now.UtcDateTime.AddDays(-30)));
        }

        // Act
        AccountCleanupSummary summary;
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var cleanup = scope.ServiceProvider.GetRequiredService<IAccountCleanupService>();
            summary = await cleanup.CleanupAsync();
        }

        // Assert
        Assert.True(summary.DeletedUnactivatedUsers >= 1);

        var remainingIds = await Persistence.QueryAsync(db => db.Users
            .Where(u => new[] { staleUnactivated.Id, freshUnactivated.Id, oldConfirmed.Id, oldUnconfirmedWithPassword.Id }.Contains(u.Id))
            .Select(u => u.Id)
            .ToListAsync());

        Assert.DoesNotContain(staleUnactivated.Id, remainingIds);
        Assert.Contains(freshUnactivated.Id, remainingIds);
        Assert.Contains(oldConfirmed.Id, remainingIds);
        Assert.Contains(oldUnconfirmedWithPassword.Id, remainingIds);
    }

    /// <summary>
    /// Czyszczenie usuwa wygasłe i odwołane Refresh Tokeny starsze niż 30 dni, zachowując aktywne oraz niedawno odwołane tokeny.
    /// </summary>
    [Fact]
    public async Task Cleanup_RefreshTokens_DeletesOnlyTokensOlderThanRetentionWindow()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero);
        Factory.TimeProvider.SetUtcNow(now);

        var (_, user) = await Data.CreateUserAsync();

        var staleExpired = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Token = AuthService.ComputeRefreshTokenHash($"stale-exp-{Guid.NewGuid():N}"),
            CreationDate = now.UtcDateTime.AddDays(-60),
            ExpiryDate = now.UtcDateTime.AddDays(-31),
            IsRevoked = false
        };
        var staleRevoked = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Token = AuthService.ComputeRefreshTokenHash($"stale-rev-{Guid.NewGuid():N}"),
            CreationDate = now.UtcDateTime.AddDays(-40),
            ExpiryDate = now.UtcDateTime.AddDays(10),
            IsRevoked = true,
            RevokedDate = now.UtcDateTime.AddDays(-31)
        };
        var recentRevoked = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Token = AuthService.ComputeRefreshTokenHash($"recent-rev-{Guid.NewGuid():N}"),
            CreationDate = now.UtcDateTime.AddDays(-10),
            ExpiryDate = now.UtcDateTime.AddDays(4),
            IsRevoked = true,
            RevokedDate = now.UtcDateTime.AddDays(-5)
        };
        var activeToken = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Token = AuthService.ComputeRefreshTokenHash($"active-{Guid.NewGuid():N}"),
            CreationDate = now.UtcDateTime.AddDays(-1),
            ExpiryDate = now.UtcDateTime.AddDays(13),
            IsRevoked = false
        };

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
            db.RefreshTokens.AddRange(staleExpired, staleRevoked, recentRevoked, activeToken);
            await db.SaveChangesAsync();
        }

        // Act
        AccountCleanupSummary summary;
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var cleanup = scope.ServiceProvider.GetRequiredService<IAccountCleanupService>();
            summary = await cleanup.CleanupAsync();
        }

        // Assert
        Assert.True(summary.DeletedRefreshTokens >= 2);

        var remainingIds = await Persistence.QueryAsync(db => db.RefreshTokens
            .Where(t => new[] { staleExpired.Id, staleRevoked.Id, recentRevoked.Id, activeToken.Id }.Contains(t.Id))
            .Select(t => t.Id)
            .ToListAsync());

        Assert.DoesNotContain(staleExpired.Id, remainingIds);
        Assert.DoesNotContain(staleRevoked.Id, remainingIds);
        Assert.Contains(recentRevoked.Id, remainingIds);
        Assert.Contains(activeToken.Id, remainingIds);
    }

    /// <summary>
    /// Ponowne wysłanie linku aktywacyjnego dla niepotwierdzonego konta odświeża jego CreatedAtUtc, chroniąc konto przed usunięciem w trakcie ważności nowego linku.
    /// </summary>
    [Fact]
    public async Task Cleanup_AfterResendingActivationOnDaySix_PreservesRefreshedUnactivatedAccount()
    {
        // Arrange
        var daySix = new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero);
        Factory.TimeProvider.SetUtcNow(daySix);

        var (_, user) = await Data.CreateUserAsync(emailConfirmed: false);
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
            await db.Users.Where(u => u.Id == user.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.CreatedAtUtc, daySix.UtcDateTime.AddDays(-6)));
        }

        using var client = CreateAnonymousClient();
        using var resendResp = await client.PostAsJsonAsync("/api/authentication/forgot-password", new
        {
            email = user.Email,
            frontendOrigin = "https://app.granary.test"
        });
        Assert.Equal(HttpStatusCode.OK, resendResp.StatusCode);

        // Act — Advance 2 days (8 days since original creation, 2 days since resend)
        Factory.TimeProvider.SetUtcNow(daySix.AddDays(2));
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var cleanup = scope.ServiceProvider.GetRequiredService<IAccountCleanupService>();
            await cleanup.CleanupAsync();
        }

        // Assert
        var stillExists = await Persistence.QueryAsync(db => db.Users.AnyAsync(u => u.Id == user.Id));
        Assert.True(stillExists);
    }
}
