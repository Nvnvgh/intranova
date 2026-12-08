using IntraNova.Auth;
using IntraNova.Common.Application;
using IntraNova.Messaging;
using IntraNova.Notifications;
using MassTransit;
using Npgsql;
using WorkerService.Consumers;
using WorkerService.Jobs;

namespace WorkerService;

/// <summary>
/// Background processing: consumes ticket events from RabbitMQ (idempotently) and turns them into
/// notifications, and runs lease-protected periodic jobs. HTTP is used only for health, metrics and
/// the operator-only job state endpoint.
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
            throw new InvalidOperationException("Set ConnectionStrings__Postgres for WorkerService.");
        }

        builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        builder.Services.AddSingleton<NotificationStore>();
        builder.Services.AddSingleton<JobLeaseStore>();

        // Schemas first; MassTransit and the jobs start after them.
        builder.Services.AddHostedService<WorkerSchemaInitializer>();
        builder.Services.AddHostedService<NotificationSchemaInitializer>();
        builder.Services.AddHealthChecks()
            .AddCheck<WorkerDatabaseHealthCheck>("worker-postgres", tags: ["ready"])
            .AddCheck<NotificationDatabaseHealthCheck>("notification-postgres", tags: ["ready"]);

        builder.Services.AddRabbitMqMessaging(builder.Configuration, bus =>
        {
            bus.AddConsumer<TicketCreatedConsumer>()
                .Endpoint(endpoint => endpoint.Name = "notification-ticket-created");
            bus.AddConsumer<TicketStatusChangedConsumer>()
                .Endpoint(endpoint => endpoint.Name = "notification-ticket-status-changed");
            bus.AddConsumer<TicketOverdueConsumer>()
                .Endpoint(endpoint => endpoint.Name = "notification-ticket-overdue");
        });

        builder.Services.AddHostedService<SlaMonitorJob>();
        builder.Services.AddHostedService<PendingTasksMetricsJob>();

        var app = builder.Build();
        WebApplicationDefaults.ConfigureApplication(app, useAuthentication: true);
        app.MapGet("/api/jobs", (JobLeaseStore jobs, CancellationToken cancellationToken) => jobs.ListAsync(cancellationToken))
            .RequireAuthorization(policy => policy.RequireRole(IntraNovaAuth.Operator))
            .WithSummary("State of periodic jobs: lease owner and expiry, attempts, last run.");

        return app;
    }
}
