using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Seeders;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Granary.Api.IntegrationTests.Tests.Infrastructure;

public sealed class AdminSeederSecurityTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Poza środowiskiem Development brak zmiennych ADMIN_EMAIL/ADMIN_PASSWORD nie może tworzyć domyślnego konta admin@granary.local.
    /// </summary>
    [Fact]
    public async Task AdminSeeder_NonDevelopmentWithoutAdminEnv_SkipsDefaultFallback()
    {
        // Arrange
        await using var prodFactory = Factory
            .WithWebHostBuilder(b => b.UseEnvironment(Environments.Production));
        await using var scope = prodFactory.Services.CreateAsyncScope();
        var seeder = scope.ServiceProvider.GetRequiredService<AdminSeeder>();

        // Act
        await seeder.SeedAdminAsync();

        // Assert
        var defaultAdminExists = await Persistence.QueryAsync(db =>
            db.Users.AnyAsync(u => u.Email == "admin@granary.local"));
        Assert.False(defaultAdminExists);
    }

    /// <summary>
    /// Jawna konfiguracja ADMIN_EMAIL oraz ADMIN_PASSWORD tworzy startowego administratora również poza środowiskiem Development.
    /// </summary>
    [Fact]
    public async Task AdminSeeder_NonDevelopmentWithExplicitCredentials_CreatesConfiguredAdmin()
    {
        // Arrange
        var explicitEmail = $"sec-admin-{Guid.NewGuid():N}@granary.test";
        await using var prodFactory = Factory
            .WithSettings(new Dictionary<string, string?>
            {
                ["ADMIN_EMAIL"] = explicitEmail,
                ["ADMIN_USERNAME"] = $"secadmin_{Guid.NewGuid():N}"[..16],
                ["ADMIN_PASSWORD"] = "StrongSeededAdminPass123!"
            })
            .WithWebHostBuilder(b => b.UseEnvironment(Environments.Production));
        await using var scope = prodFactory.Services.CreateAsyncScope();
        var seeder = scope.ServiceProvider.GetRequiredService<AdminSeeder>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        // Act
        await seeder.SeedAdminAsync();

        // Assert
        var created = await userManager.FindByEmailAsync(explicitEmail);
        Assert.NotNull(created);
        TrackUser(created.Id);
        Assert.True(await userManager.IsInRoleAsync(created, "Administrator"));
        Assert.True(created.EmailConfirmed);
    }
}
