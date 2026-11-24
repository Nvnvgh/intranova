using System.Diagnostics;
using IntraNova.Common.Observability;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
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

        // Api controllers
        builder.Services.AddControllers();
        builder.Services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
            {
                context.ProblemDetails.Extensions["traceId"] =
                    Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier;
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
        app.UseExceptionHandler();
        app.UseSerilogRequestLogging(options =>
        {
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
}
