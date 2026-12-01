using Granary.Api.Models;
using Granary.Api.Services.Localization;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Extensions;

public sealed class RequestLanguageMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(
        HttpContext context,
        ILocalizationService localizationService,
        RequestLanguageAccessor languageAccessor,
        GranaryDbContext dbContext)
    {
        var ct = context.RequestAborted;
        var resolved = await ResolveRequestLanguageAsync(context, localizationService, dbContext, ct);
        languageAccessor.SetCurrent(resolved);

        await next(context);
    }

    private static async Task<ResolvedLanguage> ResolveRequestLanguageAsync(
        HttpContext context,
        ILocalizationService localizationService,
        GranaryDbContext dbContext,
        CancellationToken ct)
    {
        // 1. Explicit ?lang= query override
        var queryLang = context.Request.Query["lang"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(queryLang))
        {
            var matchedQuery = await localizationService.TryResolveActiveLanguageAsync(queryLang, ct);
            if (matchedQuery is not null)
            {
                return matchedQuery;
            }
        }

        // 2. Accept-Language header (quality-sorted)
        var acceptLanguages = context.Request.GetTypedHeaders().AcceptLanguage;
        if (acceptLanguages is { Count: > 0 })
        {
            foreach (var candidate in acceptLanguages
                         .Where(h => !string.IsNullOrWhiteSpace(h.Value.Value) && h.Value.Value != "*")
                         .OrderByDescending(h => h.Quality ?? 1.0))
            {
                var matchedHeader = await localizationService.TryResolveActiveLanguageAsync(candidate.Value.Value, ct);
                if (matchedHeader is not null)
                {
                    return matchedHeader;
                }
            }
        }

        // 3. Authenticated user's preferred language
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var userId = context.User.GetUserId();
            if (userId != Guid.Empty)
            {
                var userLang = await dbContext.Users
                    .AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => u.Language)
                    .FirstOrDefaultAsync(ct);

                if (!string.IsNullOrWhiteSpace(userLang))
                {
                    var matchedUser = await localizationService.TryResolveActiveLanguageAsync(userLang, ct);
                    if (matchedUser is not null)
                    {
                        return matchedUser;
                    }
                }
            }
        }

        // 4. Default language
        return await localizationService.ResolveLanguageAsync(null, ct);
    }
}
