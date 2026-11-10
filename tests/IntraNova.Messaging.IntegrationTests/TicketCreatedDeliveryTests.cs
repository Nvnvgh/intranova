using IntraNova.Messaging;
using MassTransit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;
using NotificationProgram = NotificationService.Program;
using SupportProgram = SupportService.Program;

namespace IntraNova.Messaging.IntegrationTests;

public sealed class TicketCreatedDeliveryTests
{
    private static readonly string[] RabbitMqSettings =
        ["Host", "Port", "VirtualHost", "Username", "Password"];

    [Test]
    public async Task TicketCreatedPublishedBySupportReachesNotificationConsumer()
    {
        var settings = ReadBrokerSettings();
        var message = new TicketCreated(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow);
        var observer = new TicketCreatedObserver(message.EventId);

        await using var notification = NotificationProgram.BuildApplication(
            CreateBuilder(typeof(NotificationProgram), settings)
        );
        using var observerHandle = notification.Services.GetRequiredService<IBus>().ConnectConsumeObserver(observer);
        await using var support = SupportProgram.BuildApplication(CreateBuilder(typeof(SupportProgram), settings));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));

        try
        {
            // Wait for the Notification receive endpoint to bind its queue before publishing.
            await notification.StartAsync(timeout.Token);
            await support.StartAsync(timeout.Token);

            await using var scope = support.Services.CreateAsyncScope();
            var publisher = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();
            await publisher.Publish(message, timeout.Token);

            var receipt = await observer.Receipt.WaitAsync(timeout.Token);
            Assert.That(receipt.Message, Is.EqualTo(message));
            Assert.That(receipt.Endpoint.Scheme, Is.EqualTo("rabbitmq"));
            Assert.That(receipt.Endpoint.Segments[^1], Is.EqualTo("notification-ticket-created"));
        }
        finally
        {
            try
            {
                await support.StopAsync();
            }
            finally
            {
                await notification.StopAsync();
            }
        }
    }

    private static WebApplicationBuilder CreateBuilder(Type program, IReadOnlyDictionary<string, string?> settings)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = program.Assembly.GetName().Name,
            EnvironmentName = Environments.Production,
        });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.Configure<MassTransitHostOptions>(options =>
        {
            options.WaitUntilStarted = true;
            options.StartTimeout = TimeSpan.FromSeconds(30);
            options.StopTimeout = TimeSpan.FromSeconds(10);
        });
        return builder;
    }

    private static Dictionary<string, string?> ReadBrokerSettings()
    {
        var settings = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in RabbitMqSettings)
        {
            var key = $"RabbitMq__{name}";
            var value = Environment.GetEnvironmentVariable(key);
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidOperationException($"Set {key} for an isolated RabbitMQ test broker.");
            }

            settings.Add($"RabbitMq:{name}", value);
        }

        return settings;
    }

    private sealed class TicketCreatedObserver(Guid eventId) : IConsumeObserver
    {
        private readonly TaskCompletionSource<(TicketCreated Message, Uri Endpoint)> _receipt =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<(TicketCreated Message, Uri Endpoint)> Receipt => _receipt.Task;

        public Task PreConsume<T>(ConsumeContext<T> context) where T : class => Task.CompletedTask;

        public Task PostConsume<T>(ConsumeContext<T> context) where T : class
        {
            if (context.Message is TicketCreated message && message.EventId == eventId)
            {
                _receipt.TrySetResult((message, context.ReceiveContext.InputAddress));
            }

            return Task.CompletedTask;
        }

        public Task ConsumeFault<T>(ConsumeContext<T> context, Exception exception) where T : class
        {
            if (context.Message is TicketCreated message && message.EventId == eventId)
            {
                _receipt.TrySetException(exception);
            }

            return Task.CompletedTask;
        }
    }
}
