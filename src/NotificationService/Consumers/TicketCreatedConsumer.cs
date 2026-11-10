using IntraNova.Messaging;
using MassTransit;

namespace NotificationService.Consumers;

public sealed partial class TicketCreatedConsumer(ILogger<TicketCreatedConsumer> logger) : IConsumer<TicketCreated>
{
    public Task Consume(ConsumeContext<TicketCreated> context)
    {
        LogTicketCreated(logger, context.Message.EventId, context.Message.TicketId);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Received ticket creation event {EventId} for ticket {TicketId}")]
    private static partial void LogTicketCreated(ILogger logger, Guid eventId, Guid ticketId);
}
