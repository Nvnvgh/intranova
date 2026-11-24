namespace IntraNova.Messaging;

/// <summary>An employee created a ticket. EventId is unique and lets consumers ignore redeliveries.</summary>
public sealed record TicketCreated(
    Guid EventId,
    Guid TicketId,
    Guid AuthorId,
    DateTimeOffset OccurredAtUtc,
    string Title = "",
    string Priority = "Normal",
    DateTimeOffset? DueAtUtc = null);
