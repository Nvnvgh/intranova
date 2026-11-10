using IntraNova.Auth;
using IntraNova.Common.Application;
using IntraNova.Messaging;
using Npgsql;

namespace SupportService;

public static class Program
{
    public static void Main(string[] args)
    {
        BuildApplication(WebApplication.CreateBuilder(args)).Run();
    }

    public static WebApplication BuildApplication(WebApplicationBuilder builder)
    {
        WebApplicationDefaults.ConfigureBuilder(builder);
        builder.AddIntraNovaAuthentication();
        var connectionString = builder.Configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Set ConnectionStrings__Postgres to connect to PostgreSQL.");
        }

        builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        builder.Services.AddSingleton<TicketStore>();
        builder.Services.AddHostedService<SupportSchemaInitializer>();
        builder.Services.AddHealthChecks().AddCheck<SupportDatabaseHealthCheck>("support-postgres", tags: ["ready"]);

        // A publisher without consumers needs the bus endpoint to track broker availability.
        builder.Services.AddRabbitMqMessaging(builder.Configuration, startBusEndpoint: true);

        var app = builder.Build();
        WebApplicationDefaults.ConfigureApplication(app, useAuthentication: true);

        return app;
    }
}
