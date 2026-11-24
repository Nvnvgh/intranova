namespace SupportService;

public enum TicketAction
{
    /// <summary>An operator assigns a new ticket to themselves.</summary>
    Take,

    /// <summary>An operator assigns a new or in-progress ticket to a chosen operator.</summary>
    Assign,

    /// <summary>The assigned operator marks the ticket as resolved.</summary>
    Resolve,

    /// <summary>The author returns a resolved ticket to the assigned operator.</summary>
    Reopen,

    /// <summary>The author confirms the resolution and closes the ticket.</summary>
    Close
}

public enum TicketDecisionOutcome
{
    Allowed,
    NotFound,
    NotAssignee,
    AlreadyAssigned,
    InvalidState
}

public readonly record struct TicketActor(Guid Id, string Name, bool IsOperator);

public readonly record struct TicketDecision(TicketDecisionOutcome Outcome, string? NewStatus = null, Guid? NewAssigneeId = null)
{
    public bool IsAllowed => Outcome == TicketDecisionOutcome.Allowed;
}

/// <summary>
/// The ticket state machine. It is pure so the rules can be unit-tested without a database:
/// New → InProgress (Take/Assign) → Resolved (Resolve) → Closed (Close) or back to InProgress (Reopen).
/// </summary>
public static class TicketWorkflow
{
    public static TicketDecision Decide(
        string status,
        Guid authorId,
        Guid? assigneeId,
        TicketAction action,
        TicketActor actor,
        Guid? targetAssigneeId = null)
    {
        switch (action)
        {
            case TicketAction.Take:
                if (!actor.IsOperator)
                {
                    return new TicketDecision(TicketDecisionOutcome.NotAssignee);
                }

                return status == TicketStatuses.New
                    ? new TicketDecision(TicketDecisionOutcome.Allowed, TicketStatuses.InProgress, actor.Id)
                    : new TicketDecision(TicketDecisionOutcome.InvalidState);

            case TicketAction.Assign:
                if (!actor.IsOperator || targetAssigneeId is null || targetAssigneeId == Guid.Empty)
                {
                    return new TicketDecision(TicketDecisionOutcome.NotAssignee);
                }

                if (!TicketStatuses.IsOpen(status))
                {
                    return new TicketDecision(TicketDecisionOutcome.InvalidState);
                }

                return assigneeId == targetAssigneeId
                    ? new TicketDecision(TicketDecisionOutcome.AlreadyAssigned)
                    : new TicketDecision(TicketDecisionOutcome.Allowed, TicketStatuses.InProgress, targetAssigneeId);

            case TicketAction.Resolve:
                if (!actor.IsOperator || (assigneeId is { } current && current != actor.Id))
                {
                    return new TicketDecision(TicketDecisionOutcome.NotAssignee);
                }

                return status == TicketStatuses.InProgress
                    ? new TicketDecision(TicketDecisionOutcome.Allowed, TicketStatuses.Resolved, assigneeId)
                    : new TicketDecision(TicketDecisionOutcome.InvalidState);

            case TicketAction.Reopen:
            case TicketAction.Close:
                // Other users must not learn that the ticket exists.
                if (actor.Id != authorId)
                {
                    return new TicketDecision(TicketDecisionOutcome.NotFound);
                }

                if (status != TicketStatuses.Resolved)
                {
                    return new TicketDecision(TicketDecisionOutcome.InvalidState);
                }

                return new TicketDecision(
                    TicketDecisionOutcome.Allowed,
                    action == TicketAction.Reopen ? TicketStatuses.InProgress : TicketStatuses.Closed,
                    assigneeId);

            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown ticket action.");
        }
    }

    /// <summary>Who may see a ticket: every operator and its author.</summary>
    public static bool CanView(Guid authorId, TicketActor actor) => actor.IsOperator || actor.Id == authorId;

    /// <summary>Comments are accepted until the ticket is closed.</summary>
    public static bool CanComment(string status, Guid authorId, TicketActor actor) =>
        CanView(authorId, actor) && status != TicketStatuses.Closed;

    public static string Describe(TicketAction action) => action switch
    {
        TicketAction.Take => "Only a new ticket can be taken",
        TicketAction.Assign => "Only an open ticket can be assigned",
        TicketAction.Resolve => "Only a ticket in progress can be resolved",
        TicketAction.Reopen => "Only a resolved ticket can be reopened",
        TicketAction.Close => "Only a resolved ticket can be closed",
        _ => "The ticket cannot change its status"
    };
}
