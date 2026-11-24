namespace SupportService;

/// <summary>Resolution deadlines (SLA) derived from the ticket priority.</summary>
public static class TicketSla
{
    public static readonly TimeSpan MaxDeadline = TimeSpan.FromDays(365);

    public static TimeSpan ResolutionTime(string priority) => priority switch
    {
        TicketPriorities.Critical => TimeSpan.FromHours(4),
        TicketPriorities.High => TimeSpan.FromDays(1),
        TicketPriorities.Normal => TimeSpan.FromDays(3),
        TicketPriorities.Low => TimeSpan.FromDays(5),
        _ => throw new ArgumentOutOfRangeException(nameof(priority), priority, "Unknown ticket priority.")
    };

    public static DateTime CalculateDueAt(DateTime createdAtUtc, string priority) =>
        DateTime.SpecifyKind(createdAtUtc, DateTimeKind.Utc) + ResolutionTime(priority);

    /// <summary>
    /// An open ticket is overdue after its deadline; a finished ticket is overdue when it was resolved late.
    /// </summary>
    public static bool IsOverdue(string status, DateTime dueAtUtc, DateTime? resolvedAtUtc, DateTime nowUtc) =>
        TicketStatuses.IsOpen(status)
            ? nowUtc > dueAtUtc
            : resolvedAtUtc is { } resolved && resolved > dueAtUtc;

    /// <summary>An explicit deadline must be in the future and no more than a year ahead.</summary>
    public static bool IsValidExplicitDeadline(DateTimeOffset dueAt, DateTime nowUtc)
    {
        var dueAtUtc = dueAt.UtcDateTime;
        return dueAtUtc > nowUtc && dueAtUtc - nowUtc <= MaxDeadline;
    }
}
