using System.Net;
using Granary.Api.Models;
using Granary.Api.Models.Settings;
using Granary.Api.Seeders;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration.EnvironmentVariables;

namespace Granary.Api.Extensions;

public static class WebApplicationExtensions
{
    public static WebApplicationBuilder ConfigureCustomHost(this WebApplicationBuilder builder)
    {
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.ConfigurationLoader = null;
        });

        return builder;
    }

    public static WebApplicationBuilder AddDotEnvConfiguration(this WebApplicationBuilder builder)
    {
        var source = new DotEnvConfigurationSource(builder.Configuration);
        var envSourceIndex = -1;
        for (var i = 0; i < builder.Configuration.Sources.Count; i++)
        {
            if (builder.Configuration.Sources[i] is EnvironmentVariablesConfigurationSource envSource &&
                string.IsNullOrEmpty(envSource.Prefix))
            {
                envSourceIndex = i;
                break;
            }
        }

        if (envSourceIndex >= 0)
        {
            builder.Configuration.Sources.Insert(envSourceIndex, source);
        }
        else
        {
            builder.Configuration.Sources.Add(source);
        }

        return builder;
    }

    private sealed class DotEnvConfigurationSource(IConfiguration? rootConfiguration) : IConfigurationSource
    {
        public IConfigurationProvider Build(IConfigurationBuilder builder)
            => new DotEnvConfigurationProvider(rootConfiguration);
    }

    public sealed class DotEnvConfigurationProvider(IConfiguration? rootConfiguration) : ConfigurationProvider
    {
        private const string LoadFlagKey = "Configuration:LoadDotEnv";
        private readonly Lock _sync = new();
        private bool _loaded;

        public override void Load()
        {
            // Loading is deferred until read time so late host configuration overrides
            // (such as WebApplicationFactory.UseSetting / ConfigureAppConfiguration)
            // can disable .env before the file is ever read.
        }

        public override bool TryGet(string key, out string? value)
        {
            if (string.Equals(key, LoadFlagKey, StringComparison.OrdinalIgnoreCase) || !IsEnabled())
            {
                value = null;
                return false;
            }

            EnsureLoaded();
            return base.TryGet(key, out value);
        }

        public override IEnumerable<string> GetChildKeys(IEnumerable<string> earlierKeys, string? parentPath)
        {
            if (!IsEnabled())
            {
                return earlierKeys;
            }

            EnsureLoaded();
            return base.GetChildKeys(earlierKeys, parentPath);
        }

        private bool IsEnabled()
        {
            if (rootConfiguration is null)
            {
                return true;
            }

            var raw = rootConfiguration[LoadFlagKey];
            return !bool.TryParse(raw, out var enabled) || enabled;
        }

        private void EnsureLoaded()
        {
            lock (_sync)
            {
                if (_loaded)
                {
                    return;
                }

                var envFilePath = FindDotEnvPath();
                if (envFilePath is null)
                {
                    Console.WriteLine("OSTRZEŻENIE: Nie znaleziono pliku .env.");
                }
                else
                {
                    var data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                    foreach (var kvp in DotNetEnv.Env.NoEnvVars().Load(envFilePath))
                    {
                        data[kvp.Key.Replace("__", ":")] = kvp.Value;
                    }

                    Data = data;
                }

                _loaded = true;
            }
        }
    }

    private static string? FindDotEnvPath()
    {
        var currentDirectory = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        while (currentDirectory != null)
        {
            var candidate = Path.Combine(currentDirectory.FullName, ".env");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            currentDirectory = currentDirectory.Parent;
        }

        return null;
    }

    public static WebApplication UseCustomMiddlewarePipeline(this WebApplication app)
    {
        var proxyOptions = app.Configuration
            .GetSection(ForwardedHeadersProxyOptions.SectionName)
            .Get<ForwardedHeadersProxyOptions>() ?? new ForwardedHeadersProxyOptions();

        var forwardedHeadersOptions = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = proxyOptions.ForwardLimit >= 1 ? proxyOptions.ForwardLimit : 1
        };

        if (proxyOptions.TrustAllProxies)
        {
            forwardedHeadersOptions.KnownIPNetworks.Clear();
            forwardedHeadersOptions.KnownProxies.Clear();
        }
        else
        {
            foreach (var proxy in proxyOptions.KnownProxies)
            {
                if (IPAddress.TryParse(proxy?.Trim(), out var ip))
                {
                    forwardedHeadersOptions.KnownProxies.Add(ip);
                }
            }

            foreach (var network in proxyOptions.KnownNetworks)
            {
                if (!string.IsNullOrWhiteSpace(network) && System.Net.IPNetwork.TryParse(network.Trim(), out var parsedNetwork))
                {
                    forwardedHeadersOptions.KnownIPNetworks.Add(parsedNetwork);
                }
            }
        }

        app.UseForwardedHeaders(forwardedHeadersOptions);
        app.UseResponseCompression();

        var policyCollection = new HeaderPolicyCollection()
            .AddDefaultApiSecurityHeaders()
            .AddContentSecurityPolicy(csp =>
            {
                csp.AddDefaultSrc().Self();

                csp.AddImgSrc()
                   .Self()
                   .From("https:")
                   .Blob()
                   .Data();

                var connectSrc = csp.AddConnectSrc()
                    .Self()
                    .From("https://localhost:7128");

                var issuer = app.Configuration["JWT:Issuer"];
                if (!string.IsNullOrEmpty(issuer))
                {
                    connectSrc.From(issuer);
                }

                if (app.Environment.IsDevelopment())
                {
                    csp.AddStyleSrc().Self().UnsafeInline();
                    csp.AddScriptSrc().Self().UnsafeInline();
                }
                else
                {
                    csp.AddStyleSrc().Self();
                    csp.AddScriptSrc().Self();
                }
            })
            .AddCustomHeader("X-Permitted-Cross-Domain-Policies", "none")
            .AddPermissionsPolicy(p =>
            {
                p.AddCamera().None();
                p.AddMicrophone().None();
                p.AddGeolocation().None();
            })
            .RemoveServerHeader();

        app.UseSecurityHeaders(policyCollection);
        app.UseExceptionHandler();

        if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
        {
            app.UseSwagger();
        }

        if (app.Environment.IsDevelopment())
        {
            app.UseSwaggerUI();
        }

        app.UseCors();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseMiddleware<RequestLanguageMiddleware>();
        app.UseRateLimiter();
        //app.UseStaticFiles();  //gdy uzywasz wwwroot

        app.MapHealthChecks("/healthz");
        app.MapControllers();



        return app;
    }

    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<GranaryDbContext>();
        await ctx.Database.MigrateAsync();
        var seedManager = scope.ServiceProvider.GetRequiredService<SeedManager>();
        await seedManager.Seed();
    }
}