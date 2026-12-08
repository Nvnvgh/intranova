using IntraNova.Messaging;
using IntraNova.Notifications;
using MassTransit;

namespace WorkerService.Consumers;

public sealed class TicketCreatedConsumer(NotificationStore store, ILogger<TicketCreatedConsumer> logger) : IConsumer<TicketCreated>
{
    public Task Consume(ConsumeContext<TicketCreated> context) =>
        NotificationFanOut.HandleAsync(context, store, logger, context.Message.EventId, nameof(TicketCreated),
            NotificationRouter.Route(context.Message));
}

public sealed class TicketStatusChangedConsumer(NotificationStore store, ILogger<TicketStatusChangedConsumer> logger)
    : IConsumer<TicketStatusChanged>
{
    public Task Consume(ConsumeContext<TicketStatusChanged> context) =>
        NotificationFanOut.HandleAsync(context, store, logger, context.Message.EventId, nameof(TicketStatusChanged),
            NotificationRouter.Route(context.Message));
}

public sealed class TicketOverdueConsumer(NotificationStore store, ILogger<TicketOverdueConsumer> logger) : IConsumer<TicketOverdue>
{
    public Task Consume(ConsumeContext<TicketOverdue> context) =>
        NotificationFanOut.HandleAsync(context, store, logger, context.Message.EventId, nameof(TicketOverdue),
            NotificationRouter.Route(context.Message));
}

internal static partial class NotificationFanOut
{
    /// <summary>
    /// Stores the notifications once per event and announces each one to NotificationService for SignalR delivery.
    /// A redelivered event (same EventId) is acknowledged without duplicates; database or broker errors
    /// propagate so MassTransit retries the message and finally moves it to the _error queue.
    /// </summary>
    internal static async Task HandleAsync(
        ConsumeContext context,
        NotificationStore store,
        ILogger logger,
        Guid eventId,
        string eventType,
        IReadOnlyList<NotificationDraft> drafts)
    {
        var stored = await store.SaveAsync(eventId, eventType, drafts, context.CancellationToken);
        if (stored.Count == 0 && drafts.Count > 0)
        {
            WorkerMetrics.Duplicates.WithLabels(eventType).Inc();
            LogDuplicate(logger, eventType, eventId);
            return;
        }

        foreach (var notification in stored)
        {
            await context.Publish(new NotificationCreated(
                notification.Id,
                notification.Id,
                notification.Draft.RecipientId,
                notification.Draft.RecipientRole,
                notification.Draft.Kind,
                notification.Draft.TicketId,
                notification.Draft.Message,
                DateTime.SpecifyKind(notification.CreatedAt, DateTimeKind.Utc)), context.CancellationToken);
        }

        WorkerMetrics.Processed.WithLabels(eventType).Inc();
        LogStored(logger, stored.Count, eventType, eventId);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Stored and announced {Count} notifications for {EventType} {IntegrationEventId}")]
    private static partial void LogStored(ILogger logger, int count, string eventType, Guid integrationEventId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Skipped duplicate {EventType} {IntegrationEventId}")]
    private static partial void LogDuplicate(ILogger logger, string eventType, Guid integrationEventId);
}
