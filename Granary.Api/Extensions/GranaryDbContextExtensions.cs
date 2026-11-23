using Granary.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Extensions;

public static class GranaryDbContextExtensions
{
    public static async Task ExecuteInTransactionAsync(
        this GranaryDbContext dbContext,
        Func<CancellationToken, Task> action,
        CancellationToken ct = default)
    {
        var executionStrategy = dbContext.Database.CreateExecutionStrategy();
        await executionStrategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
            try
            {
                await action(ct);
                await transaction.CommitAsync(ct);
            }
            catch
            {
                await transaction.RollbackAsync(ct);
                dbContext.ChangeTracker.Clear();
                throw;
            }
        });
    }

    public static async Task<T> ExecuteInTransactionAsync<T>(
        this GranaryDbContext dbContext,
        Func<CancellationToken, Task<T>> action,
        CancellationToken ct = default)
    {
        var executionStrategy = dbContext.Database.CreateExecutionStrategy();
        return await executionStrategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
            try
            {
                var result = await action(ct);
                await transaction.CommitAsync(ct);
                return result;
            }
            catch
            {
                await transaction.RollbackAsync(ct);
                dbContext.ChangeTracker.Clear();
                throw;
            }
        });
    }
}
