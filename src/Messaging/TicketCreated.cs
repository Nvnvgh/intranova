namespace IntraNova.Messaging;

public sealed record TicketCreated(Guid EventId, Guid TicketId, Guid AuthorId, DateTimeOffset OccurredAtUtc);
