using IntraNova.Auth;
using IntraNova.Common.Application;
using IntraNova.Messaging;
using IntraNova.Notifications;
using MassTransit;
using Npgsql;
using NotificationService.Realtime;

namespace NotificationService;

/// <summary>
/// Real-time notification delivery: a SignalR hub pushes notifications to browsers as soon as
/// WorkerService announces them, and a REST API returns the notification feed and marks it read.
/// </summary>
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
        builder.Services.AddHostedService<NotificationSchemaInitializer>();
        builder.Services.AddHealthChecks().AddCheck<NotificationDatabaseHealthCheck>("notification-postgres", tags: ["ready"]);
        builder.Services.AddSignalR();

        builder.Services.AddRabbitMqMessaging(builder.Configuration, bus =>
        {
            // A temporary, per-instance queue: every replica gets every notification for its own connections.
            bus.AddConsumer<NotificationCreatedConsumer>().Endpoint(endpoint =>
            {
                endpoint.Name = "realtime-notifications";
                endpoint.InstanceId = "-" + Environment.MachineName;
                endpoint.Temporary = true;
            });
        });

        var app = builder.Build();
        WebApplicationDefaults.ConfigureApplication(app, useAuthentication: true);
        NotificationEndpoints.Map(app);
        app.MapHub<NotificationsHub>(NotificationsHub.Path);

        return app;
    }
}
