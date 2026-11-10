using System.ComponentModel.DataAnnotations;

namespace SupportService;

public sealed record Ticket(
    Guid Id,
    string Title,
    string Description,
    Guid AuthorId,
    Guid? AssigneeId,
    string Status,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public sealed class CreateTicketRequest
{
    [Required]
    [StringLength(160)]
    public string Title { get; init; } = string.Empty;

    [Required]
    [StringLength(4000)]
    public string Description { get; init; } = string.Empty;
}

public sealed class ChangeTicketStatusRequest
{
    [Required]
    public string Status { get; init; } = string.Empty;
}

internal static class TicketStatuses
{
    public const string New = "New";
    public const string InProgress = "InProgress";
    public const string Resolved = "Resolved";
}
