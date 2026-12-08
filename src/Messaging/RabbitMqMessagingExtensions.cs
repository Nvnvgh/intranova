using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntraNova.Messaging;

public static class RabbitMqMessagingExtensions
{
    public static IServiceCollection AddRabbitMqMessaging(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<IBusRegistrationConfigurator>? configure = null,
        bool startBusEndpoint = false)
    {
        var settings = configuration.GetSection("RabbitMq");
        var host = settings["Host"] ?? "localhost";
        var port = settings.GetValue<ushort>("Port", 5672);
        var virtualHost = settings["VirtualHost"] ?? "/";
        var username = settings["Username"];
        var password = settings["Password"];

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException("Set RabbitMq__Username and RabbitMq__Password to connect to RabbitMQ.");
        }

        return services.AddMassTransit(bus =>
        {
            // Do not send MassTransit usage telemetry from company infrastructure.
            bus.DisableUsageTelemetry();
            configure?.Invoke(bus);
            bus.UsingRabbitMq((context, rabbitMq) =>
            {
                rabbitMq.AutoStart = startBusEndpoint;
                rabbitMq.Host(host, port, virtualHost, endpoint =>
                {
                    endpoint.Username(username);
                    endpoint.Password(password);
                });
                // Transient failures (database restart, network blip) are retried with backoff. A message that
                // still fails, or cannot be deserialized (poison message), goes to the endpoint's <queue>_error
                // queue (dead-letter queue); a message type without a consumer goes to <queue>_skipped.
                rabbitMq.UseMessageRetry(retry => retry.Exponential(
                    5, TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(500)));
                rabbitMq.UseConsumeFilter(typeof(CorrelationConsumeFilter<>), context);
                rabbitMq.UsePublishFilter(typeof(CorrelationPublishFilter<>), context);
                rabbitMq.ConfigureEndpoints(context);
            });
        });
    }
}
