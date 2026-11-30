using Granary.Api.Jobs;
using Granary.Api.Models;
using Granary.Api.Models.Settings;
using Granary.Api.Seeders;
using Granary.Api.Services.Ai;
using Granary.Api.Services.Auth;
using Granary.Api.Services.Catalog;
using Granary.Api.Services.Email;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Notifications;
using Granary.Api.Services.Pantry;
using Granary.Api.Services.Profile;
using Granary.Api.Services.Recipes;
using Granary.Api.Services.Shopping;
using Granary.Api.Services.Storage;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace Granary.Api.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddCustomAuthentication(this IServiceCollection services)
    {
        services.AddOptions<JwtSettings>()
            .Configure<IConfiguration>((options, config) =>
            {
                config.GetSection(JwtSettings.SectionName).Bind(options);
            })
            .Validate(
                o => !string.IsNullOrWhiteSpace(o.Secret) && Encoding.UTF8.GetByteCount(o.Secret) >= 32,
                "JWT:Secret musi być skonfigurowany i mieć co najmniej 32 bajty (256 bitów).")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Issuer), "JWT:Issuer musi być skonfigurowany.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Audience), "JWT:Audience musi być skonfigurowany.")
            .ValidateOnStart();

        services.AddOptions<FrontendOriginsOptions>()
            .Configure<IConfiguration>((options, config) =>
            {
                config.GetSection(FrontendOriginsOptions.SectionName).Bind(options);
                options.UserBaseUrl = FirstNonWhiteSpace(
                    config["FrontendOrigins:UserBaseUrl"],
                    config["FRONTEND_BASE_URL"],
                    options.UserBaseUrl) ?? string.Empty;
                options.AdminBaseUrl = FirstNonWhiteSpace(
                    config["FrontendOrigins:AdminBaseUrl"],
                    config["ADMIN_BASE_URL"],
                    options.AdminBaseUrl);
            })
            .Validate(
                o => FrontendUrlBuilder.IsValidHttpOrigin(o.UserBaseUrl),
                "FRONTEND_BASE_URL (FrontendOrigins:UserBaseUrl) musi być poprawnym adresem http/https.")
            .Validate(
                o => string.IsNullOrWhiteSpace(o.AdminBaseUrl) || FrontendUrlBuilder.IsValidHttpOrigin(o.AdminBaseUrl),
                "ADMIN_BASE_URL (FrontendOrigins:AdminBaseUrl) musi być poprawnym adresem http/https.")
            .ValidateOnStart();

        services.AddSingleton<IFrontendUrlBuilder, FrontendUrlBuilder>();

        services.ConfigureExternalCookie(options =>
        {
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.HttpOnly = true;
        });

        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
        })
        .AddJwtBearer(options =>
        {
            options.IncludeErrorDetails = true;

            options.Events = new JwtBearerEvents
            {
                OnAuthenticationFailed = context =>
                {
                    Console.WriteLine($"[BŁĄD WALIDACJI JWT]: {context.Exception.GetType().Name} - {context.Exception.Message}");
                    return Task.CompletedTask;
                },
                OnTokenValidated = async context =>
                {
                    var tokenStampClaim = context.Principal?.FindFirst("security_stamp");
                    if (tokenStampClaim is null)
                    {
                        return;
                    }

                    var userIdRaw = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier)
                        ?? context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Sub);
                    if (!Guid.TryParse(userIdRaw, out var userId))
                    {
                        context.Fail("Nieprawidłowy identyfikator użytkownika w tokenie.");
                        return;
                    }

                    var db = context.HttpContext.RequestServices.GetRequiredService<GranaryDbContext>();
                    var timeProvider = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>();
                    var userState = await db.Users
                        .AsNoTracking()
                        .Where(u => u.Id == userId)
                        .Select(u => new
                        {
                            u.SecurityStamp,
                            u.LockoutEnabled,
                            u.LockoutEnd
                        })
                        .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

                    if (userState is null
                        || !string.Equals(userState.SecurityStamp, tokenStampClaim.Value, StringComparison.Ordinal)
                        || (userState.LockoutEnabled && userState.LockoutEnd.HasValue && userState.LockoutEnd > timeProvider.GetUtcNow()))
                    {
                        context.Fail("Sesja użytkownika została unieważniona lub konto jest zablokowane.");
                    }
                },
                OnChallenge = async context =>
                {
                    context.HandleResponse();
                    if (!context.Response.HasStarted)
                    {
                        var problemDetails = ProblemDetailsHelper.CreateFromServiceError(
                            context.HttpContext,
                            CommonErrors.Unauthorized());
                        await ProblemDetailsHelper.WriteAsync(context.HttpContext, problemDetails, context.HttpContext.RequestAborted);
                    }
                },
                OnForbidden = async context =>
                {
                    if (!context.Response.HasStarted)
                    {
                        var problemDetails = ProblemDetailsHelper.CreateFromServiceError(
                            context.HttpContext,
                            CommonErrors.Forbidden());
                        await ProblemDetailsHelper.WriteAsync(context.HttpContext, problemDetails, context.HttpContext.RequestAborted);
                    }
                }
            };
        })
        .AddGoogle(options =>
        {
            options.CorrelationCookie.SameSite = SameSiteMode.None;
            options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
            options.CorrelationCookie.Path = "/";
            options.CorrelationCookie.HttpOnly = true;
            options.CorrelationCookie.IsEssential = true;

            options.Events.OnRemoteFailure = async context =>
            {
                string? requestedOrigin = null;
                if (context.Properties?.Items.TryGetValue("frontendOrigin", out var origin) == true)
                {
                    requestedOrigin = origin;
                }

                var urlBuilder = context.HttpContext.RequestServices.GetRequiredService<IFrontendUrlBuilder>();
                var frontendUrl = urlBuilder.ResolveAllowedOrigin(requestedOrigin);
                var error = context.Failure?.Message ?? "Błąd logowania przez Google";
                if (frontendUrl is null)
                {
                    context.HandleResponse();
                    if (!context.Response.HasStarted)
                    {
                        var problemDetails = ProblemDetailsHelper.CreateFromServiceError(
                            context.HttpContext,
                            ServiceError.Validation("Auth.DisallowedOrigin", "Niedozwolony adres powrotny frontendu."));
                        await ProblemDetailsHelper.WriteAsync(
                            context.HttpContext,
                            problemDetails,
                            context.HttpContext.RequestAborted);
                    }

                    return;
                }

                context.Response.Redirect(urlBuilder.BuildExternalLoginErrorUrl(frontendUrl, error));
                context.HandleResponse();
            };
        });

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<Microsoft.Extensions.Options.IOptions<JwtSettings>>((options, jwtOptions) =>
            {
                var jwtSettings = jwtOptions.Value;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = jwtSettings.Issuer,
                    ValidAudience = jwtSettings.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.Secret)),
                    ClockSkew = TimeSpan.FromMinutes(1)
                };
            });

        services.AddOptions<Microsoft.AspNetCore.Authentication.Google.GoogleOptions>(Microsoft.AspNetCore.Authentication.Google.GoogleDefaults.AuthenticationScheme)
            .Configure<IConfiguration>((options, config) =>
            {
                options.ClientId = config["GOOGLE_CLIENT_ID"] ?? string.Empty;
                options.ClientSecret = config["GOOGLE_CLIENT_SECRET"] ?? string.Empty;
            });

        services.AddAuthorization(options =>
        {
            options.AddPolicy("DeploySecretOrAdmin", policy =>
                policy.RequireAssertion(context =>
                {
                    if (context.User.Identity?.IsAuthenticated == true &&
                        context.User.IsInRole("Administrator"))
                    {
                        return true;
                    }

                    if (context.Resource is not HttpContext httpContext)
                    {
                        return false;
                    }

                    var configuredSecret = httpContext.RequestServices
                        .GetRequiredService<IOptions<DeploySecurityOptions>>()
                        .Value
                        .DeploySecret;

                    return HasValidDeploySecret(httpContext.Request.Headers, configuredSecret);
                }));
        });

        return services;
    }

    public static IServiceCollection AddCustomCors(this IServiceCollection services)
    {
        services.AddCors();
        services.AddOptions<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>()
            .Configure<IFrontendUrlBuilder>((options, urlBuilder) =>
            {
                var allowedOrigins = urlBuilder.GetAllowedOrigins();
                options.AddDefaultPolicy(policy =>
                {
                    if (allowedOrigins.Length > 0)
                    {
                        policy.WithOrigins(allowedOrigins);
                    }

                    policy
                          .AllowAnyHeader()
                          .AllowAnyMethod()
                          .AllowCredentials();
                });
            });

        return services;
    }

    public static IServiceCollection AddCustomSwagger(this IServiceCollection services)
    {
        services.AddSwaggerGen(c =>
        {
            c.SwaggerDoc("v1", new OpenApiInfo { Title = "Granary Api", Version = "v1" });

            c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                In = ParameterLocation.Header,
                Description = "Please enter a valid token",
                Name = "Authorization",
                Type = SecuritySchemeType.Http,
                BearerFormat = "JWT",
                Scheme = "Bearer"
            });

            c.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("Bearer", document)] = []
            });

            var xmlFile = $"{System.Reflection.Assembly.GetExecutingAssembly().GetName().Name}.xml";
            var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
            if (File.Exists(xmlPath))
            {
                c.IncludeXmlComments(xmlPath);
            }
        });

        return services;
    }

    public static IServiceCollection AddCustomRateLimiter(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IAuthIdentifierRateLimiter, AuthIdentifierRateLimiter>();

        services.AddRateLimiter(options =>
        {
            options.AddPolicy("LoginPolicy", httpContext =>
            {
                var ip = httpContext.Connection.RemoteIpAddress?.ToString()
                    ?? httpContext.Request.Headers.Host.ToString();
                var path = (httpContext.Request.Path.Value ?? string.Empty)
                    .TrimEnd('/')
                    .ToLowerInvariant();

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"{ip}:{path}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        AutoReplenishment = true,
                        Window = TimeSpan.FromMinutes(1),
                        PermitLimit = 15,
                        QueueLimit = 0
                    });
            });

            options.AddPolicy("OutboundEmailPolicy", httpContext =>
            {
                var userId = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? httpContext.User.FindFirstValue(JwtRegisteredClaimNames.Sub);
                var partitionKey = !string.IsNullOrWhiteSpace(userId)
                    ? $"user:{userId}"
                    : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? httpContext.Request.Headers.Host.ToString()}";

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: partitionKey,
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        AutoReplenishment = true,
                        Window = TimeSpan.FromMinutes(15),
                        PermitLimit = 5,
                        QueueLimit = 0
                    });
            });

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? httpContext.Request.Headers.Host.ToString(),
                    factory: partition => new FixedWindowRateLimiterOptions
                    {
                        AutoReplenishment = true,
                        PermitLimit = 60,
                        Window = TimeSpan.FromMinutes(1)
                    }));

            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                if (!context.HttpContext.Response.HasStarted)
                {
                    var problemDetails = ProblemDetailsHelper.CreateFromServiceError(
                        context.HttpContext,
                        ServiceError.RateLimited(
                            "RateLimit.Exceeded",
                            "Przekroczono limit żądań. Spróbuj ponownie za chwilę."));
                    await ProblemDetailsHelper.WriteAsync(
                        context.HttpContext,
                        problemDetails,
                        cancellationToken);
                }
            };
        });

        return services;
    }

    public static IServiceCollection AddBusinessServices(this IServiceCollection services)
    {
        // Seedery
        services.AddScoped<RoleSeeder>();
        services.AddScoped<AdminSeeder>();
        services.AddScoped<SeedManager>();
        services.AddScoped<CategorySeeder>();
        services.AddScoped<ProductSeeder>();
        services.AddScoped<RecipeSeeder>();
        services.AddScoped<LanguageSeeder>();
        services.AddScoped<DietSeeder>();

        // Serwisy domenowe
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IAccountCleanupService, AccountCleanupService>();
        services.AddScoped<IUserManagementService, UserManagementService>();
        services.AddScoped<IEmailService, EmailService>();
        services.AddScoped<IEmailSender, EmailSender>();
        services.AddScoped<ICatalogProductService, CatalogProductService>();
        services.AddScoped<IShoppingListService, ShoppingListService>();
        services.AddScoped<IPantryItemService, PantryItemService>();
        services.AddScoped<IRecipeService, RecipeService>();
        services.AddScoped<IProfileService, ProfileService>();
        services.AddScoped<IAdminRecipeService, AdminRecipeService>();
        services.AddScoped<IAdminCategoryService, AdminCategoryService>();

        // Lokalizacja & Serwisy AI
        services.AddScoped<ILocalizationService, LocalizationService>();
        services.AddScoped<IAiTranslationService, AiTranslationService>();
        services.AddGroqHttpClient();
        services.AddPollinationsHttpClient();
        services.AddScoped<IAiImageService, AiImageService>();
        services.AddScoped<IAiVisionProductService, AiVisionProductService>();

        // Powiadomienia w tle
        services.AddHostedService<ExpiryNotificationWorker>();
        services.AddHttpClient<IWebPushTransport, WebPushClientTransport>();
        services.AddScoped<INotificationService, NotificationService>();

        services.AddOptions<AiOptions>()
            .Configure<IConfiguration>((options, config) =>
            {
                config.GetSection(AiOptions.SectionName).Bind(options);
                options.GroqApiKey = FirstNonWhiteSpace(
                    config["Ai:GroqApiKey"],
                    config["Groq:ApiKey"],
                    config["GROQ_API_KEY"],
                    options.GroqApiKey) ?? string.Empty;
                options.GroqModel = FirstNonWhiteSpace(
                    config["Ai:GroqModel"],
                    config["Groq:Model"],
                    options.GroqModel,
                    "openai/gpt-oss-20b")!;
                options.GroqVisionModel = FirstNonWhiteSpace(
                    config["Ai:GroqVisionModel"],
                    config["Groq:VisionModel"],
                    options.GroqVisionModel,
                    "qwen/qwen3.8-27b")!;
                options.PollinationsApiKey = FirstNonWhiteSpace(
                    config["Ai:PollinationsApiKey"],
                    config["Pollinations:ApiKey"],
                    config["POLLINATIONS_API_KEY"],
                    options.PollinationsApiKey) ?? string.Empty;
            });

        services.AddOptions<VapidOptions>()
            .Configure<IConfiguration>((options, config) =>
            {
                config.GetSection(VapidOptions.SectionName).Bind(options);
                options.Subject = FirstNonWhiteSpace(
                    config["Vapid:Subject"],
                    config["VAPID_SUBJECT"],
                    options.Subject,
                    "mailto:admin@granary.pl")!;
                options.PublicKey = FirstNonWhiteSpace(
                    config["Vapid:PublicKey"],
                    config["VAPID_PUBLIC_KEY"],
                    options.PublicKey) ?? string.Empty;
                options.PrivateKey = FirstNonWhiteSpace(
                    config["Vapid:PrivateKey"],
                    config["VAPID_PRIVATE_KEY"],
                    options.PrivateKey) ?? string.Empty;
            });

        services.AddOptions<EmailOptions>()
            .Configure<IConfiguration>((options, config) =>
            {
                config.GetSection(EmailOptions.SectionName).Bind(options);
            });

        services.AddOptions<DeploySecurityOptions>()
            .Configure<IConfiguration>((options, config) =>
            {
                config.GetSection(DeploySecurityOptions.SectionName).Bind(options);
                options.DeploySecret = FirstNonWhiteSpace(
                    config["DeploySecurity:Secret"],
                    config["DeploySecurity:DeploySecret"],
                    config["DEPLOY_SECRET"],
                    options.DeploySecret);
            });

        services.AddOptions<FileStorageSettings>()
            .Configure<IConfiguration>((options, config) =>
                config.GetSection(FileStorageSettings.SectionName).Bind(options))
            .Validate(
                o => FrontendUrlBuilder.IsValidHttpOrigin(o.Url),
                "Supabase:Url musi być poprawnym adresem http/https.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Key), "Supabase:Key musi być skonfigurowany.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Bucket), "Supabase:Bucket musi być skonfigurowany.")
            .ValidateOnStart();

        services.AddHttpClient<IFileStorageService, FileStorageService>();

        return services;
    }

    public static IHttpClientBuilder AddGroqHttpClient(this IServiceCollection services)
        => services.AddHttpClient<IGroqClient, GroqClient>(client =>
        {
            client.BaseAddress = new Uri("https://api.groq.com/openai/v1/");
            client.Timeout = TimeSpan.FromSeconds(45);
        });

    public static IHttpClientBuilder AddPollinationsHttpClient(this IServiceCollection services)
        => services.AddHttpClient<IPollinationsImageClient, PollinationsImageClient>(client =>
        {
            client.BaseAddress = new Uri("https://image.pollinations.ai/");
            client.Timeout = TimeSpan.FromSeconds(45);
        });

    private static bool HasValidDeploySecret(IHeaderDictionary headers, string? configuredSecret)
    {
        if (string.IsNullOrWhiteSpace(configuredSecret) ||
            !headers.TryGetValue("X-Deploy-Secret", out var headerValues))
        {
            return false;
        }

        var providedSecret = headerValues.FirstOrDefault();
        if (string.IsNullOrEmpty(providedSecret))
        {
            return false;
        }

        var expectedBytes = Encoding.UTF8.GetBytes(configuredSecret);
        var providedBytes = Encoding.UTF8.GetBytes(providedSecret);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }

    private static string? FirstNonWhiteSpace(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate.Trim();
            }
        }

        return null;
    }
}