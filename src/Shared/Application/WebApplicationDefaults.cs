using Microsoft.AspNetCore.Diagnostics.HealthChecks;

namespace IntraNova.Common.Application;

public static class WebApplicationDefaults
{
    public static void ConfigureBuilder(WebApplicationBuilder builder)
    {
        // Api controllers
        builder.Services.AddControllers();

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

    public static void ConfigureApplication(WebApplication app)
    {
        // Liveness: execute no dependency checks.
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });

        // Readiness: execute only checks tagged "ready".
        app.MapHealthChecks(
            "/health/ready",
            new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }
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
