using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IntraNova.Common.Application;

public static class WebApplicationDefaults
{
    public static void ConfigureBuilder(WebApplicationBuilder builder)
    {
        // Api controllers
        builder.Services.AddControllers();
        builder.Services.AddProblemDetails();

        // Swagger
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen();

        // Health checks
        builder.Services.AddHealthChecks();

        // Supposed to be used with following:
        // builder.Services.AddHealthChecks()
        // .AddDbContextCheck<SomeDbContext>(
        //     name: "some_database",
        //     tags: new[] { "ready" })
    }

    public static void ConfigureApplication(WebApplication app, bool useAuthentication = false)
    {
        app.UseExceptionHandler();
        if (useAuthentication)
        {
            app.UseStatusCodePages();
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

        // Swagger
        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        // Api controllers
        app.MapControllers();
    }
}
