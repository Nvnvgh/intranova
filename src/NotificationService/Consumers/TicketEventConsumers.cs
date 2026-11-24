using IntraNova.Messaging;
using MassTransit;

namespace NotificationService.Consumers;

public sealed class TicketCreatedConsumer(NotificationStore store, ILogger<TicketCreatedConsumer> logger) : IConsumer<TicketCreated>
{
    public Task Consume(ConsumeContext<TicketCreated> context) =>
        ConsumerLog.SaveAsync(store, logger, context.Message.EventId, nameof(TicketCreated),
            NotificationRouter.Route(context.Message), context.CancellationToken);
}

public sealed class TicketStatusChangedConsumer(NotificationStore store, ILogger<TicketStatusChangedConsumer> logger)
    : IConsumer<TicketStatusChanged>
{
    public Task Consume(ConsumeContext<TicketStatusChanged> context) =>
        ConsumerLog.SaveAsync(store, logger, context.Message.EventId, nameof(TicketStatusChanged),
            NotificationRouter.Route(context.Message), context.CancellationToken);
}

public sealed class TicketOverdueConsumer(NotificationStore store, ILogger<TicketOverdueConsumer> logger) : IConsumer<TicketOverdue>
{
    public Task Consume(ConsumeContext<TicketOverdue> context) =>
        ConsumerLog.SaveAsync(store, logger, context.Message.EventId, nameof(TicketOverdue),
            NotificationRouter.Route(context.Message), context.CancellationToken);
}

internal static partial class ConsumerLog
{
    /// <summary>
    /// Stores the notifications once per event. A redelivered event (same EventId) is acknowledged
    /// without creating duplicates; database errors propagate so MassTransit retries the message.
    /// </summary>
    internal static async Task SaveAsync(
        NotificationStore store,
        ILogger logger,
        Guid eventId,
        string eventType,
        IReadOnlyList<NotificationDraft> drafts,
        CancellationToken cancellationToken)
    {
        if (await store.SaveAsync(eventId, eventType, drafts, cancellationToken))
        {
            NotificationMetrics.Processed.WithLabels(eventType).Inc();
            LogStored(logger, eventType, eventId, drafts.Count);
        }
        else
        {
            NotificationMetrics.Duplicates.WithLabels(eventType).Inc();
            LogDuplicate(logger, eventType, eventId);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Stored {Count} notifications for {EventType} {EventId}")]
    private static partial void LogStored(ILogger logger, string eventType, Guid eventId, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Skipped duplicate {EventType} {EventId}")]
    private static partial void LogDuplicate(ILogger logger, string eventType, Guid eventId);
}
