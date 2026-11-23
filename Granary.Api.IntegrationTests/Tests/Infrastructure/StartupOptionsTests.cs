using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.Settings;
using Granary.Api.Services.Auth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Granary.Api.IntegrationTests.Tests.Infrastructure;

public sealed class StartupOptionsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Błędne lub puste ustawienia krytyczne (JWT, adresy frontendu, Supabase) muszą zatrzymać start aplikacji wyjątkiem OptionsValidationException.
    /// </summary>
    [Theory]
    [InlineData("JWT:Secret", "too-short-secret")]
    [InlineData("JWT:Secret", "")]
    [InlineData("JWT:Issuer", "")]
    [InlineData("JWT:Audience", "")]
    [InlineData("FRONTEND_BASE_URL", "")]
    [InlineData("FRONTEND_BASE_URL", "javascript:alert(1)")]
    [InlineData("ADMIN_BASE_URL", "ftp://invalid.granary.test")]
    [InlineData("Supabase:Url", "not-a-url")]
    [InlineData("Supabase:Key", "")]
    [InlineData("Supabase:Bucket", "")]
    public async Task StartupOptions_InvalidCriticalSetting_ThrowsOptionsValidationException(string key, string invalidValue)
    {
        // Arrange
        await using var invalidFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            [key] = invalidValue
        });

        // Act
        var ex = Assert.Throws<OptionsValidationException>(() => _ = invalidFactory.Services);

        // Assert
        Assert.NotEmpty(ex.Failures);
    }

    /// <summary>
    /// Puste klucze główne w konfiguracji powinny automatycznie przełączyć się na klucze zapasowe (np. z .env) oraz zachować wartości domyślne.
    /// </summary>
    [Fact]
    public async Task StartupOptions_EmptyPrimaryKeys_FallbackToSecondaryKeysAndDefaults()
    {
        // Arrange
        await using var customFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            ["FrontendOrigins:UserBaseUrl"] = "",
            ["FRONTEND_BASE_URL"] = "https://fallback.granary.test",
            ["Groq:ApiKey"] = "",
            ["GROQ_API_KEY"] = "fallback-groq-key",
            ["Groq:Model"] = "",
            ["VAPID_SUBJECT"] = ""
        });

        // Act
        var originsOptions = customFactory.Services.GetRequiredService<IOptions<FrontendOriginsOptions>>().Value;
        var aiOptions = customFactory.Services.GetRequiredService<IOptions<AiOptions>>().Value;
        var vapidOptions = customFactory.Services.GetRequiredService<IOptions<VapidOptions>>().Value;
        var urlBuilder = customFactory.Services.GetRequiredService<IFrontendUrlBuilder>();

        // Assert
        Assert.Equal("https://fallback.granary.test", originsOptions.UserBaseUrl);
        Assert.Contains("https://fallback.granary.test", urlBuilder.GetAllowedOrigins());
        Assert.Equal("fallback-groq-key", aiOptions.GroqApiKey);
        Assert.Equal("openai/gpt-oss-20b", aiOptions.GroqModel);
        Assert.Equal("mailto:admin@granary.pl", vapidOptions.Subject);
    }

    /// <summary>
    /// Brak opcjonalnych kluczy funkcji pobocznych (AI, SMTP, WebPush VAPID) nie może blokować uruchomienia hosta ani podstawowych endpointów.
    /// </summary>
    [Fact]
    public async Task StartupOptions_BlankOptionalFeatureKeys_BootSuccessfully()
    {
        // Arrange
        await using var customFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            ["GROQ_API_KEY"] = "",
            ["Groq:ApiKey"] = "",
            ["POLLINATIONS_API_KEY"] = "",
            ["Pollinations:ApiKey"] = "",
            ["VAPID_PUBLIC_KEY"] = "",
            ["VAPID_PRIVATE_KEY"] = "",
            ["Email:SmtpHost"] = "",
            ["Email:SmtpUser"] = "",
            ["Email:SmtpPassword"] = ""
        });
        using var client = customFactory.CreateClient();

        // Act
        using var response = await client.GetAsync("/api/languages");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>
    /// Brak poświadczeń Google OAuth powoduje błąd wyzwania przechwycony przez GlobalExceptionHandler jako bezpieczne 500 ProblemDetails.
    /// </summary>
    [Fact]
    public async Task StartupOptions_MissingGoogleCredentials_Returns500OnGoogleChallenge()
    {
        // Arrange
        await using var customFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            ["GOOGLE_CLIENT_ID"] = "",
            ["GOOGLE_CLIENT_SECRET"] = ""
        });
        using var client = customFactory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        // Act
        using var response = await client.GetAsync("/api/authentication/external-login?provider=Google");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.InternalServerError,
            "Server.InternalError");
    }
}
