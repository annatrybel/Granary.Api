using Granary.Api.Extensions;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

// ==========================================
// ŁADOWANIE KONFIGURACJI (.env) & HOST
// ==========================================
builder.AddDotEnvConfiguration();
builder.ConfigureCustomHost();

// ==========================================
// BAZA DANYCH I IDENTITY
// ==========================================
builder.Services.AddDbContext<GranaryDbContext>((sp, options) =>
{
    var configuration = sp.GetRequiredService<IConfiguration>();
    var rawConnectionString = configuration.GetValue<bool>("IS_IN_CONTAINER")
        ? configuration.GetConnectionString("DefaultConnection")
        : configuration.GetConnectionString("DefaultConnection_LOCAL");

    options.UseNpgsql(ConnectionStringConverter.Convert(rawConnectionString ?? string.Empty));
});

builder.Services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
{
    options.Password.RequireDigit = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireUppercase = true;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.AllowedForNewUsers = true;
})
    .AddEntityFrameworkStores<GranaryDbContext>()
    .AddDefaultTokenProviders();

builder.Services.Configure<PasswordHasherOptions>(options => options.IterationCount = 210_000);

// ==========================================
// REJESTRACJA METOD ROZSZERZAJĄCYCH (DI)
// ==========================================
builder.Services.AddCustomAuthentication();
builder.Services.AddCustomCors();
builder.Services.AddCustomRateLimiter();
builder.Services.AddCustomSwagger();
builder.Services.AddBusinessServices();

builder.Services.AddMemoryCache();
builder.Services.AddHealthChecks();
builder.Services.AddResponseCompression();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
            ProblemDetailsHelper.ToJsonResult(
                ProblemDetailsHelper.CreateFromModelState(context.HttpContext, context.ModelState));
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddEndpointsApiExplorer();

// ==========================================
// PIPELINE APLIKACJI & INICJALIZACJA
// ==========================================
var app = builder.Build();

app.UseCustomMiddlewarePipeline();

if (app.Configuration.GetValue("Database:AutoInitialize", true))
{
    await app.InitializeDatabaseAsync();
}

app.Run();

public partial class Program;