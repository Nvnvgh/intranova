namespace IntraNova.Messaging;

/// <summary>
/// WorkerService stored a notification; NotificationService pushes it to connected browsers over SignalR.
/// Either RecipientId (one user) or RecipientRole (everyone with the role) is set.
/// </summary>
public sealed record NotificationCreated(
    Guid EventId,
    Guid NotificationId,
    Guid? RecipientId,
    string? RecipientRole,
    string Kind,
    Guid TicketId,
    string Message,
    DateTimeOffset CreatedAtUtc);
