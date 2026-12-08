using System.Diagnostics;
using IntraNova.Common.Observability;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Prometheus;
using Serilog;

namespace IntraNova.Common.Application;

public static class WebApplicationDefaults
{
    public static void ConfigureBuilder(WebApplicationBuilder builder)
    {
        builder.AddIntraNovaObservability();
        builder.Services.Configure<FeatureFlags>(builder.Configuration.GetSection(FeatureFlags.SectionName));
        builder.AddIntraNovaRateLimiting();

        // Services are reachable only through the nginx gateway inside the cluster, so its
        // X-Forwarded-For is trusted to recover the client address for rate limiting and logs.
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownNetworks.Clear();
            options.KnownProxies.Clear();
        });

        // Api controllers
        builder.Services.AddControllers();
        builder.Services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
            {
                context.ProblemDetails.Extensions["traceId"] =
                    Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier;
                if (CorrelationContext.Current is { } correlationId)
                {
                    context.ProblemDetails.Extensions["correlationId"] = correlationId.ToString();
                }
            };
        });
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

        // Swagger
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen();

        // Health checks: services add their dependency checks with the "ready" tag.
        builder.Services.AddHealthChecks();
    }

    public static void ConfigureApplication(WebApplication app, bool useAuthentication = false)
    {
        var features = app.Services.GetRequiredService<IOptions<FeatureFlags>>().Value;
        LogFeatures(app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("IntraNova.Features"),
            features.RateLimiting, features.RealtimeNotifications, features.SlaMonitor);

        app.UseForwardedHeaders();
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseExceptionHandler();
        app.UseSerilogRequestLogging(options =>
        {
            // The static Log.Logger is intentionally left unset (several hosts share a process in tests),
            // so the middleware must use the host's logger explicitly or request logs are dropped.
            options.Logger = app.Services.GetRequiredService<Serilog.ILogger>();
            // Probes and scrapes run every few seconds and would drown out real requests.
            options.GetLevel = (context, _, exception) =>
                exception is not null || context.Response.StatusCode >= StatusCodes.Status500InternalServerError
                    ? Serilog.Events.LogEventLevel.Error
                    : IsInfrastructurePath(context.Request.Path)
                        ? Serilog.Events.LogEventLevel.Verbose
                        : Serilog.Events.LogEventLevel.Information;
        });
        app.UseStatusCodePages();
        app.UseHttpMetrics();

        if (useAuthentication)
        {
            app.UseAuthentication();
            app.UseAuthorization();
        }

        if (features.RateLimiting)
        {
            app.UseRateLimiter();
        }

        // Liveness: execute no dependency checks.
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });

        // Readiness: execute only checks tagged "ready".
        app.MapHealthChecks(
            "/health/ready",
            new HealthCheckOptions
            {
                Predicate = check => check.Tags.Contains("ready"),
                ResultStatusCodes =
                {
                    [HealthStatus.Degraded] = StatusCodes.Status503ServiceUnavailable
                }
            }
        );

        // Prometheus scrape endpoint.
        app.MapMetrics("/metrics");

        // Swagger
        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        // Api controllers
        app.MapControllers();
    }

    internal static bool IsInfrastructurePath(PathString path) =>
        path.StartsWithSegments("/health") || path.StartsWithSegments("/metrics");

    private static void LogFeatures(Microsoft.Extensions.Logging.ILogger logger, bool rateLimiting, bool realtimeNotifications, bool slaMonitor) =>
        FeatureLog(logger, rateLimiting, realtimeNotifications, slaMonitor, null);

    private static readonly Action<Microsoft.Extensions.Logging.ILogger, bool, bool, bool, Exception?> FeatureLog =
        LoggerMessage.Define<bool, bool, bool>(LogLevel.Information, new EventId(1, "FeatureFlags"),
            "Feature flags: RateLimiting={RateLimiting}, RealtimeNotifications={RealtimeNotifications}, SlaMonitor={SlaMonitor}");
}
