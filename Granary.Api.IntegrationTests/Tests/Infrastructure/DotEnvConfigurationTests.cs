using Granary.Api.Extensions;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Tests.Infrastructure;

public sealed class DotEnvConfigurationTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    private readonly string _dotEnvPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".env");
    private bool _previousExisted;
    private string? _previousContent;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _previousExisted = File.Exists(_dotEnvPath);
        _previousContent = _previousExisted ? await File.ReadAllTextAsync(_dotEnvPath) : null;
    }

    public override async Task DisposeAsync()
    {
        if (_previousExisted && _previousContent is not null)
        {
            await File.WriteAllTextAsync(_dotEnvPath, _previousContent);
        }
        else if (File.Exists(_dotEnvPath))
        {
            File.Delete(_dotEnvPath);
        }

        await base.DisposeAsync();
    }

    /// <summary>
    /// Flaga Configuration:LoadDotEnv = false musi całkowicie zablokować wczytywanie lokalnego pliku .env.
    /// </summary>
    [Fact]
    public async Task DotEnv_WhenDisabled_IgnoresEnvFile()
    {
        // Arrange
        await File.WriteAllTextAsync(_dotEnvPath, "DOTENV_ONLY_KEY=from-dotenv\nAllowedHosts=from-dotenv.example");
        await using var disabledFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            ["Configuration:LoadDotEnv"] = "false"
        });

        // Act
        var config = disabledFactory.Services.GetRequiredService<IConfiguration>();

        // Assert
        Assert.Null(config["DOTENV_ONLY_KEY"]);
        Assert.Equal("*", config["AllowedHosts"]);
    }

    /// <summary>
    /// Gdy LoadDotEnv = true, wartości z .env (w tym zagnieżdżone klucze z podwójnym podkreśleniem) nadpisują ustawienia z appsettings.json.
    /// </summary>
    [Fact]
    public async Task DotEnv_WhenEnabled_LoadsKeysAboveJsonConfiguration()
    {
        // Arrange
        await File.WriteAllTextAsync(_dotEnvPath, string.Join('\n',
            "AllowedHosts=from-dotenv.example",
            "DOTENV_ONLY_KEY=from-dotenv",
            "NESTED__KEY=from-dotenv-nested"));

        await using var enabledFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            ["Configuration:LoadDotEnv"] = "true"
        });

        // Act
        var config = enabledFactory.Services.GetRequiredService<IConfiguration>();

        // Assert
        Assert.Equal("from-dotenv", config["DOTENV_ONLY_KEY"]);
        Assert.Equal("from-dotenv-nested", config["NESTED:KEY"]);
        Assert.Equal("from-dotenv.example", config["AllowedHosts"]);
    }

    /// <summary>
    /// Zmienne środowiskowe systemu i nadpisania hosta testowego muszą mieć wyższy priorytet niż plik .env.
    /// </summary>
    [Fact]
    public async Task DotEnv_HostAndEnvironmentOverrides_TakePrecedenceOverEnvFile()
    {
        // Arrange
        await File.WriteAllTextAsync(_dotEnvPath, "TEST_OVERRIDDEN_KEY=from-dotenv");
        await using var enabledFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            ["Configuration:LoadDotEnv"] = "true",
            ["TEST_OVERRIDDEN_KEY"] = "from-test-host"
        });

        // Act
        var config = enabledFactory.Services.GetRequiredService<IConfiguration>();
        var providers = ((IConfigurationRoot)config).Providers.ToList();
        var jsonProviderIndex = providers.FindLastIndex(p => p is JsonConfigurationProvider);
        var dotEnvProviderIndex = providers.FindIndex(p => p is WebApplicationExtensions.DotEnvConfigurationProvider);
        var envVarsProviderIndex = providers.FindLastIndex(p => p is EnvironmentVariablesConfigurationProvider);

        // Assert
        Assert.Equal("from-test-host", config["TEST_OVERRIDDEN_KEY"]);
        Assert.True(jsonProviderIndex >= 0);
        Assert.True(dotEnvProviderIndex > jsonProviderIndex);
        Assert.True(envVarsProviderIndex > dotEnvProviderIndex);
    }
}
