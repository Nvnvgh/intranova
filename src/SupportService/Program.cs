using IntraNova.Auth;
using IntraNova.Common.Application;
using IntraNova.Messaging;
using Npgsql;
using SupportService.Outbox;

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

        var identityUrl = builder.Configuration["Services:IdentityUrl"];
        builder.Services.AddHttpClient<IOperatorDirectory, HttpOperatorDirectory>(client =>
        {
            if (!string.IsNullOrWhiteSpace(identityUrl))
            {
                client.BaseAddress = new Uri(identityUrl.TrimEnd('/') + "/", UriKind.Absolute);
            }

            client.Timeout = TimeSpan.FromSeconds(5);
        });

        builder.Services.AddRabbitMqMessaging(builder.Configuration, startBusEndpoint: true);

        // Background workers start after the schema initializer has finished.
        builder.Services.AddHostedService<OutboxPublisher>();
        builder.Services.AddHostedService<SlaMonitor>();

        var app = builder.Build();
        WebApplicationDefaults.ConfigureApplication(app, useAuthentication: true);

        return app;
    }
}
