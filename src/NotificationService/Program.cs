using IntraNova.Auth;
using IntraNova.Common.Application;
using IntraNova.Messaging;
using MassTransit;
using Npgsql;
using NotificationService.Consumers;

namespace NotificationService;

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
            throw new InvalidOperationException("Set ConnectionStrings__Postgres for NotificationService.");
        }

        builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        builder.Services.AddSingleton<NotificationStore>();
        // Registered before MassTransit so the schema exists before consumers start.
        builder.Services.AddHostedService<NotificationSchemaInitializer>();
        builder.Services.AddHealthChecks().AddCheck<NotificationDatabaseHealthCheck>("notification-postgres", tags: ["ready"]);

        builder.Services.AddRabbitMqMessaging(builder.Configuration, bus =>
        {
            bus.AddConsumer<TicketCreatedConsumer>()
                .Endpoint(endpoint => endpoint.Name = "notification-ticket-created");
            bus.AddConsumer<TicketStatusChangedConsumer>()
                .Endpoint(endpoint => endpoint.Name = "notification-ticket-status-changed");
            bus.AddConsumer<TicketOverdueConsumer>()
                .Endpoint(endpoint => endpoint.Name = "notification-ticket-overdue");
        });

        var app = builder.Build();
        WebApplicationDefaults.ConfigureApplication(app, useAuthentication: true);
        NotificationEndpoints.Map(app);

        return app;
    }
}
