using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Utils;

public sealed class PersistenceAssert(GranaryApiFactory factory)
{
    public async Task AssertEntityDeletedAsync<TEntity>(Guid id) where TEntity : class
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        var entity = await db.Set<TEntity>().FindAsync(id);
        Assert.Null(entity);
    }

    public async Task AssertEntityExistsAsync<TEntity>(Guid id) where TEntity : class
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        var entity = await db.Set<TEntity>().FindAsync(id);
        Assert.NotNull(entity);
    }

    public async Task AssertNotificationDetachedAsync(Guid notificationId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        var notification = await db.Notifications
            .AsNoTracking()
            .FirstOrDefaultAsync(n => n.Id == notificationId);

        Assert.NotNull(notification);
        Assert.Null(notification.PantryItemId);
    }

    public async Task<TResult> QueryAsync<TResult>(Func<GranaryDbContext, Task<TResult>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        return await query(db);
    }

    public async Task ExecuteAsync(Func<GranaryDbContext, Task> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        await action(db);
    }
}
