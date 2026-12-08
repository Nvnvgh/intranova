using System.Diagnostics;
using IntraNova.Common.Application;
using IntraNova.Common.Observability;
using IntraNova.Messaging;
using MassTransit;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Prometheus;

namespace NotificationService.Realtime;

/// <summary>What the browser receives over SignalR. traceId and correlationId link it to Jaeger and Kibana.</summary>
public sealed record RealtimeNotification(
    Guid Id,
    string Kind,
    Guid TicketId,
    string Message,
    DateTimeOffset CreatedAt,
    string? TraceId,
    Guid? CorrelationId);

/// <summary>
/// Pushes notifications stored by WorkerService to connected browsers. Each replica consumes from its own
/// temporary queue, so every replica receives every notification and can reach its own connections.
/// </summary>
public sealed partial class NotificationCreatedConsumer(
    IHubContext<NotificationsHub> hub,
    IOptions<FeatureFlags> features,
    ILogger<NotificationCreatedConsumer> logger) : IConsumer<NotificationCreated>
{
    private static readonly Counter Pushed = Metrics.CreateCounter(
        "intranova_signalr_notifications_pushed_total", "Notifications pushed to SignalR groups.", "kind");

    public async Task Consume(ConsumeContext<NotificationCreated> context)
    {
        var message = context.Message;
        var group = NotificationGroups.For(message.RecipientId, message.RecipientRole);
        if (!features.Value.RealtimeNotifications || group is null)
        {
            return;
        }

        // A span for the SignalR hop completes the trace WebAPI → RabbitMQ → Worker → DB → RabbitMQ → SignalR.
        using var activity = ObservabilityExtensions.ActivitySource.StartActivity("SignalR push", ActivityKind.Producer);
        activity?.SetTag("signalr.hub", nameof(NotificationsHub));
        activity?.SetTag("signalr.method", NotificationsHub.NotificationMethod);
        activity?.SetTag("signalr.group", group);

        await hub.Clients.Group(group).SendAsync(
            NotificationsHub.NotificationMethod,
            new RealtimeNotification(
                message.NotificationId,
                message.Kind,
                message.TicketId,
                message.Message,
                message.CreatedAtUtc,
                Activity.Current?.TraceId.ToString(),
                CorrelationContext.Current),
            context.CancellationToken);

        Pushed.WithLabels(message.Kind).Inc();
        LogPushed(logger, message.NotificationId, group);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pushed notification {NotificationId} to SignalR group {Group}")]
    private static partial void LogPushed(ILogger logger, Guid notificationId, string group);
}
