namespace IntraNova.Messaging;

/// <summary>An open ticket passed its resolution deadline. Published once per deadline.</summary>
public sealed record TicketOverdue(
    Guid EventId,
    Guid TicketId,
    Guid AuthorId,
    Guid? AssigneeId,
    string Title,
    DateTimeOffset DueAtUtc,
    DateTimeOffset OccurredAtUtc);
