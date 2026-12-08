using System.Security.Cryptography;
using MassTransit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace IntraNova.Messaging.IntegrationTests;

internal static class IntegrationTestHost
{
    private static readonly string[] RabbitMqSettings =
        ["Host", "Port", "VirtualHost", "Username", "Password"];

    internal static Dictionary<string, string?> ReadSettings()
    {
        var settings = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["ConnectionStrings:Postgres"] = ReadRequiredSetting("ConnectionStrings__Postgres"),
            ["Jwt:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)),
        };

        foreach (var name in RabbitMqSettings)
        {
            settings.Add($"RabbitMq:{name}", ReadRequiredSetting($"RabbitMq__{name}"));
        }

        return settings;
    }

    internal static WebApplicationBuilder CreateBuilder(Type program, IReadOnlyDictionary<string, string?> settings)
    {
        // These hosts run in one test process. Let each MassTransit bus create
        // its log context rather than inheriting a disposed host's logger.
        LogContext.Current = null;
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = program.Assembly.GetName().Name,
            EnvironmentName = Environments.Production,
        });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.Configure<MassTransitHostOptions>(options =>
        {
            options.WaitUntilStarted = true;
            options.StartTimeout = TimeSpan.FromSeconds(30);
            options.StopTimeout = TimeSpan.FromSeconds(10);
        });
        return builder;
    }

    internal static async Task StopAsync(WebApplication application)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await application.StopAsync(timeout.Token);
    }

    private static string ReadRequiredSetting(string key)
    {
        var value = Environment.GetEnvironmentVariable(key);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"Set {key} for the isolated integration test infrastructure.");
        }

        return value;
    }
}

internal sealed class RunningHttpApplication(WebApplication application, HttpClient client) : IAsyncDisposable
{
    internal HttpClient Client { get; } = client;

    internal static async Task<RunningHttpApplication> StartAsync(
        WebApplication application,
        CancellationToken cancellationToken)
    {
        try
        {
            await application.StartAsync(cancellationToken);
            var baseAddress = new Uri(application.Urls.Single(), UriKind.Absolute);
            return new RunningHttpApplication(application, new HttpClient
            {
                BaseAddress = baseAddress,
                Timeout = TimeSpan.FromSeconds(15),
            });
        }
        catch
        {
            await application.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        try
        {
            await IntegrationTestHost.StopAsync(application);
        }
        finally
        {
            await application.DisposeAsync();
        }
    }
}
