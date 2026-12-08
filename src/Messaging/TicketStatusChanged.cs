namespace IntraNova.Messaging;

/// <summary>A ticket was taken, assigned, resolved, reopened or closed.</summary>
public sealed record TicketStatusChanged(
    Guid EventId,
    Guid TicketId,
    Guid AuthorId,
    string Title,
    string Action,
    string? FromStatus,
    string ToStatus,
    Guid? AssigneeId,
    Guid ChangedBy,
    DateTimeOffset OccurredAtUtc);
