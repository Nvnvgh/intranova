using System.ComponentModel.DataAnnotations;

namespace SupportService;

public sealed record Ticket(
    Guid Id,
    string Title,
    string Description,
    string Priority,
    string Status,
    Guid AuthorId,
    string? AuthorName,
    Guid? AssigneeId,
    string? AssigneeName,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime DueAt,
    DateTime? ResolvedAt)
{
    /// <summary>Computed on every read so the value always reflects the current time.</summary>
    public bool IsOverdue => TicketSla.IsOverdue(Status, DueAt, ResolvedAt, DateTime.UtcNow);
}

public sealed record TicketHistoryEntry(
    long Id,
    Guid TicketId,
    string Action,
    Guid ActorId,
    string? ActorName,
    string? FromStatus,
    string ToStatus,
    Guid? AssigneeId,
    string? AssigneeName,
    string? Note,
    DateTime CreatedAt);

public sealed record TicketComment(
    Guid Id,
    Guid TicketId,
    Guid AuthorId,
    string AuthorName,
    string AuthorRole,
    string Body,
    DateTime CreatedAt);

public sealed class CreateTicketRequest
{
    [Required]
    [StringLength(160)]
    public string Title { get; init; } = string.Empty;

    [Required]
    [StringLength(4000)]
    public string Description { get; init; } = string.Empty;

    /// <summary>Low, Normal (default), High or Critical. Defines the resolution deadline.</summary>
    public string? Priority { get; init; }
}

public sealed class ChangeTicketStatusRequest
{
    [Required]
    public string Status { get; init; } = string.Empty;
}

public sealed class AssignTicketRequest
{
    [Required]
    public Guid AssigneeId { get; init; }
}

public sealed class ChangeTicketDeadlineRequest
{
    /// <summary>New priority. When <see cref="DueAt"/> is omitted, the deadline is recalculated from it.</summary>
    [Required]
    public string Priority { get; init; } = string.Empty;

    /// <summary>Explicit deadline in UTC. Must be in the future.</summary>
    public DateTimeOffset? DueAt { get; init; }
}

public sealed class AddCommentRequest
{
    [Required]
    [StringLength(2000)]
    public string Body { get; init; } = string.Empty;
}

public static class TicketStatuses
{
    public const string New = "New";
    public const string InProgress = "InProgress";
    public const string Resolved = "Resolved";
    public const string Closed = "Closed";

    public static readonly IReadOnlyList<string> All = [New, InProgress, Resolved, Closed];

    public static bool IsOpen(string status) => status is New or InProgress;
}

public static class TicketPriorities
{
    public const string Low = "Low";
    public const string Normal = "Normal";
    public const string High = "High";
    public const string Critical = "Critical";

    public static readonly IReadOnlyList<string> All = [Low, Normal, High, Critical];

    /// <summary>Accepts a priority name in any letter case; rejects numbers and unknown values.</summary>
    public static string? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return All.FirstOrDefault(priority => string.Equals(priority, trimmed, StringComparison.OrdinalIgnoreCase));
    }
}
