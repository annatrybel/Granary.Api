using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Seeders;
using Granary.Api.Services.Ai;
using Granary.Api.Services.Notifications;
using Granary.Api.Services.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.PostgreSql;

namespace Granary.Api.IntegrationTests.Fixtures;

[CollectionDefinition(Name)]
public sealed class GranaryApiCollection : ICollectionFixture<GranaryApiFactory>
{
    public const string Name = "GranaryApi";
}

public sealed class GranaryApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string TestJwtSecret = "integration-test-super-secret-jwt-signing-key-2026-granary!";
    public const string TestJwtIssuer = "https://api.granary.test";
    public const string TestJwtAudience = "https://app.granary.test";

    private static int _clientSequence;

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("granary_test")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public string ConnectionString => _postgres.GetConnectionString();

    public FakeEmailSender EmailSender => Services.GetRequiredService<FakeEmailSender>();

    public FakeFileStorageService FileStorage => Services.GetRequiredService<FakeFileStorageService>();

    public FakeGroqClient GroqClient => Services.GetRequiredService<FakeGroqClient>();

    public FakePollinationsImageClient PollinationsClient => Services.GetRequiredService<FakePollinationsImageClient>();

    public FakeWebPushTransport WebPushTransport => Services.GetRequiredService<FakeWebPushTransport>();

    public ConfigurableTimeProvider TimeProvider => Services.GetRequiredService<ConfigurableTimeProvider>();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        await db.Database.MigrateAsync();

        var roleSeeder = scope.ServiceProvider.GetRequiredService<RoleSeeder>();
        await roleSeeder.SeedRolesAsync();

        var languageSeeder = scope.ServiceProvider.GetRequiredService<LanguageSeeder>();
        await languageSeeder.SeedAsync();

        var categorySeeder = scope.ServiceProvider.GetRequiredService<CategorySeeder>();
        await categorySeeder.SeedAsync();

        var dietSeeder = scope.ServiceProvider.GetRequiredService<DietSeeder>();
        await dietSeeder.SeedAsync();
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Configuration:LoadDotEnv", "false");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IS_IN_CONTAINER"] = "false",
                ["Database:AutoInitialize"] = "false",
                ["BackgroundJobs:Enabled"] = "false",
                ["ForwardedHeaders:TrustAllProxies"] = "true",
                ["ConnectionStrings:DefaultConnection_LOCAL"] = _postgres.GetConnectionString(),
                ["ConnectionStrings:DefaultConnection"] = _postgres.GetConnectionString(),
                ["JWT:Secret"] = TestJwtSecret,
                ["JWT:Issuer"] = TestJwtIssuer,
                ["JWT:Audience"] = TestJwtAudience,
                ["FRONTEND_BASE_URL"] = "https://app.granary.test",
                ["ADMIN_BASE_URL"] = "https://admin.granary.test",
                ["GOOGLE_CLIENT_ID"] = "test-google-client-id",
                ["GOOGLE_CLIENT_SECRET"] = "test-google-client-secret",
                ["GROQ_API_KEY"] = "",
                ["Groq:ApiKey"] = "",
                ["POLLINATIONS_API_KEY"] = "",
                ["Pollinations:ApiKey"] = "",
                ["VAPID_PUBLIC_KEY"] = "",
                ["Vapid:AllowedEndpointHosts:0"] = "push.granary.test",
                ["Supabase:Url"] = "https://storage.granary.test",
                ["Supabase:Key"] = "test-supabase-key",
                ["Supabase:Bucket"] = "images"
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<ConfigurableTimeProvider>();
            services.AddSingleton<TimeProvider>(sp => sp.GetRequiredService<ConfigurableTimeProvider>());

            services.RemoveAll<IEmailSender>();
            services.AddSingleton<FakeEmailSender>();
            services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<FakeEmailSender>());

            services.RemoveAll<IFileStorageService>();
            services.AddSingleton<FakeFileStorageService>();
            services.AddSingleton<IFileStorageService>(sp => sp.GetRequiredService<FakeFileStorageService>());

            services.RemoveAll<IGroqClient>();
            services.AddSingleton<FakeGroqClient>();
            services.AddSingleton<IGroqClient>(sp => sp.GetRequiredService<FakeGroqClient>());

            services.RemoveAll<IPollinationsImageClient>();
            services.AddSingleton<FakePollinationsImageClient>();
            services.AddSingleton<IPollinationsImageClient>(sp => sp.GetRequiredService<FakePollinationsImageClient>());

            services.RemoveAll<IWebPushTransport>();
            services.AddSingleton<FakeWebPushTransport>();
            services.AddSingleton<IWebPushTransport>(sp => sp.GetRequiredService<FakeWebPushTransport>());
        });
    }

    public void ResetFakes()
    {
        EmailSender.Clear();
        EmailSender.SetFailure(null);
        FileStorage.Reset();
        GroqClient.Reset();
        PollinationsClient.Reset();
        WebPushTransport.Reset();
        TimeProvider.Reset();
    }

    public WebApplicationFactory<Program> WithSettings(
        IReadOnlyDictionary<string, string?> overrides,
        Action<IServiceCollection>? configureServices = null)
    {
        return WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(overrides);
            });

            if (configureServices is not null)
            {
                builder.ConfigureServices(configureServices);
            }
        });
    }

    public HttpClient CreateAnonymousClient()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        AttachDistinctIp(client);
        return client;
    }

    public HttpClient CreateClientWithBearer(string jwt, WebApplicationFactory<Program>? customFactory = null)
    {
        var hostFactory = customFactory ?? this;
        var client = hostFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        AttachDistinctIp(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        return client;
    }

    public static string MintUserJwt(
        ApplicationUser user,
        string role = "User",
        DateTimeOffset? now = null,
        bool includeSecurityStamp = false)
    {
        List<Claim> claims =
        [
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.UserName ?? string.Empty),
            new(ClaimTypes.Email, user.Email ?? string.Empty),
            new(ClaimTypes.Role, role),
            new("role", role)
        ];

        if (includeSecurityStamp)
        {
            claims.Add(new("security_stamp", user.SecurityStamp ?? string.Empty));
        }

        return MintJwt(
            now ?? System.TimeProvider.System.GetUtcNow(),
            [.. claims]);
    }

    public static string MintJwt(params Claim[] claims)
        => MintJwt(System.TimeProvider.System.GetUtcNow(), claims);

    public static string MintJwt(DateTimeOffset now, params Claim[] claims)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestJwtSecret));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(
            issuer: TestJwtIssuer,
            audience: TestJwtAudience,
            claims: claims,
            expires: now.UtcDateTime.AddMinutes(15),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }

    public static void AttachDistinctIp(HttpClient client)
    {
        var seq = Interlocked.Increment(ref _clientSequence);
        var octet3 = seq / 250 % 250 + 1;
        var octet4 = seq % 250 + 1;
        client.DefaultRequestHeaders.Remove("X-Forwarded-For");
        client.DefaultRequestHeaders.Add("X-Forwarded-For", $"10.42.{octet3}.{octet4}");
    }
}
