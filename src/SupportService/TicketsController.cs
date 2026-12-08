using IntraNova.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace SupportService;

[ApiController]
[Route("api/tickets")]
[Authorize(Roles = IntraNovaAuth.Employee + "," + IntraNovaAuth.Operator)]
public sealed class TicketsController(TicketStore tickets, IOperatorDirectory operators) : ControllerBase
{
    private const int MaxIdempotencyKeyLength = 100;

    /// <summary>Creates a ticket. Send the same Idempotency-Key to retry safely without duplicates.</summary>
    [HttpPost]
    [Authorize(Roles = IntraNovaAuth.Employee)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<Ticket>> Create(
        CreateTicketRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var title = ValidateText(request.Title, nameof(request.Title));
        var description = ValidateText(request.Description, nameof(request.Description));
        var priority = request.Priority is null ? TicketPriorities.Normal : TicketPriorities.Parse(request.Priority);
        if (priority is null)
        {
            ModelState.AddModelError(nameof(request.Priority), "Use Low, Normal, High or Critical.");
        }

        if (idempotencyKey is not null && !IsValidIdempotencyKey(idempotencyKey))
        {
            ModelState.AddModelError("Idempotency-Key", "Use 1–100 visible ASCII characters.");
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var (ticket, created) = await tickets.CreateAsync(title, description, priority!, Actor(), idempotencyKey, cancellationToken);
        if (!created)
        {
            return Ok(ticket);
        }

        SupportMetrics.TicketsCreated.WithLabels(ticket.Priority).Inc();
        return CreatedAtAction(nameof(Get), new { id = ticket.Id }, ticket);
    }

    /// <summary>
    /// Employees see their own tickets; operators see the whole queue.
    /// Filters: status, assignee=me (operators), overdue=true.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<List<Ticket>>> List(
        [FromQuery] string? status,
        [FromQuery] string? assignee,
        [FromQuery] bool overdue,
        CancellationToken cancellationToken)
    {
        if (status is not null && !TicketStatuses.All.Contains(status))
        {
            ModelState.AddModelError(nameof(status), "Use New, InProgress, Resolved or Closed.");
        }

        if (assignee is not null && assignee != "me")
        {
            ModelState.AddModelError(nameof(assignee), "The only supported value is 'me'.");
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var filter = new TicketListFilter(
            AuthorFilter(),
            assignee == "me" ? User.GetUserId() : null,
            status,
            overdue);
        return await tickets.ListAsync(filter, cancellationToken);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<Ticket>> Get(Guid id, CancellationToken cancellationToken)
    {
        var ticket = await tickets.GetAsync(id, AuthorFilter(), cancellationToken);
        return ticket is null ? TicketNotFound() : Ok(ticket);
    }

    [HttpGet("{id:guid}/history")]
    public async Task<ActionResult<List<TicketHistoryEntry>>> History(Guid id, CancellationToken cancellationToken)
    {
        if (await tickets.GetAsync(id, AuthorFilter(), cancellationToken) is null)
        {
            return TicketNotFound();
        }

        return await tickets.GetHistoryAsync(id, cancellationToken);
    }

    [HttpGet("{id:guid}/comments")]
    public async Task<ActionResult<List<TicketComment>>> Comments(Guid id, CancellationToken cancellationToken)
    {
        if (await tickets.GetAsync(id, AuthorFilter(), cancellationToken) is null)
        {
            return TicketNotFound();
        }

        return await tickets.GetCommentsAsync(id, cancellationToken);
    }

    [HttpPost("{id:guid}/comments")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    public async Task<ActionResult<TicketComment>> AddComment(Guid id, AddCommentRequest request, CancellationToken cancellationToken)
    {
        var body = ValidateText(request.Body, nameof(request.Body));
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var ticket = await tickets.GetAsync(id, AuthorFilter(), cancellationToken);
        if (ticket is null)
        {
            return TicketNotFound();
        }

        var actor = Actor();
        if (!TicketWorkflow.CanComment(ticket.Status, ticket.AuthorId, actor))
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                type: "urn:intranova:support:ticket-closed",
                title: "A closed ticket does not accept comments");
        }

        var comment = await tickets.AddCommentAsync(id, actor, body, cancellationToken);
        return Created($"/api/tickets/{id:D}/comments", comment);
    }

    [HttpPost("{id:guid}/take")]
    [Authorize(Roles = IntraNovaAuth.Operator)]
    public Task<ActionResult<Ticket>> Take(Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(id, TicketAction.Take, null, cancellationToken);

    /// <summary>Assigns the ticket to the chosen operator (or reassigns it).</summary>
    [HttpPost("{id:guid}/assign")]
    [Authorize(Roles = IntraNovaAuth.Operator)]
    public async Task<ActionResult<Ticket>> Assign(Guid id, AssignTicketRequest request, CancellationToken cancellationToken)
    {
        if (request.AssigneeId == Guid.Empty)
        {
            ModelState.AddModelError(nameof(request.AssigneeId), "Choose an operator.");
            return ValidationProblem(ModelState);
        }

        OperatorInfo target;
        if (request.AssigneeId == User.GetUserId())
        {
            target = new OperatorInfo(request.AssigneeId, User.GetUserName());
        }
        else
        {
            var lookup = await operators.FindOperatorAsync(request.AssigneeId, BearerToken(), cancellationToken);
            switch (lookup.Status)
            {
                case OperatorLookupStatus.Found:
                    target = lookup.Operator!;
                    break;
                case OperatorLookupStatus.Unavailable:
                    return Problem(
                        statusCode: StatusCodes.Status503ServiceUnavailable,
                        type: "urn:intranova:support:identity-unavailable",
                        title: "The user directory is temporarily unavailable");
                default:
                    ModelState.AddModelError(nameof(request.AssigneeId), "The assignee must be an existing operator.");
                    return ValidationProblem(ModelState);
            }
        }

        return await ChangeAsync(id, TicketAction.Assign, target, cancellationToken);
    }

    /// <summary>
    /// Operators set "Resolved". The ticket author sets "Closed" to confirm the resolution
    /// or "InProgress" to reopen a resolved ticket.
    /// </summary>
    [HttpPatch("{id:guid}/status")]
    public async Task<ActionResult<Ticket>> ChangeStatus(Guid id, ChangeTicketStatusRequest request, CancellationToken cancellationToken)
    {
        var isOperator = User.IsInRole(IntraNovaAuth.Operator);
        TicketAction? action = (request.Status, isOperator) switch
        {
            (TicketStatuses.Resolved, true) => TicketAction.Resolve,
            (TicketStatuses.Closed, false) => TicketAction.Close,
            (TicketStatuses.InProgress, false) => TicketAction.Reopen,
            _ => null
        };

        if (action is null)
        {
            if (TicketStatuses.All.Contains(request.Status) && request.Status != TicketStatuses.New)
            {
                return Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    type: "urn:intranova:support:status-forbidden",
                    title: "Your role cannot set this status");
            }

            ModelState.AddModelError(nameof(request.Status), "The status must be Resolved, Closed or InProgress.");
            return ValidationProblem(ModelState);
        }

        return await ChangeAsync(id, action.Value, null, cancellationToken);
    }

    /// <summary>Changes the priority and the resolution deadline of an open ticket.</summary>
    [HttpPatch("{id:guid}/deadline")]
    [Authorize(Roles = IntraNovaAuth.Operator)]
    public async Task<ActionResult<Ticket>> ChangeDeadline(Guid id, ChangeTicketDeadlineRequest request, CancellationToken cancellationToken)
    {
        var priority = TicketPriorities.Parse(request.Priority);
        if (priority is null)
        {
            ModelState.AddModelError(nameof(request.Priority), "Use Low, Normal, High or Critical.");
        }

        if (request.DueAt is { } dueAt && !TicketSla.IsValidExplicitDeadline(dueAt, DateTime.UtcNow))
        {
            ModelState.AddModelError(nameof(request.DueAt), "The deadline must be in the future and within one year.");
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var result = await tickets.ChangeDeadlineAsync(id, Actor(), priority!, request.DueAt, cancellationToken);
        return result.Outcome switch
        {
            TicketDecisionOutcome.Allowed => Ok(result.Ticket),
            TicketDecisionOutcome.NotFound => TicketNotFound(),
            _ => Problem(
                statusCode: StatusCodes.Status409Conflict,
                type: "urn:intranova:support:ticket-invalid-state",
                title: "Only an open ticket can get a new deadline")
        };
    }

    private TicketActor Actor() =>
        new(User.GetUserId(), User.GetUserName(), User.IsInRole(IntraNovaAuth.Operator));

    private Guid? AuthorFilter() => User.IsInRole(IntraNovaAuth.Operator) ? null : User.GetUserId();

    private string BearerToken()
    {
        var header = Request.Headers[HeaderNames.Authorization].ToString();
        return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header["Bearer ".Length..].Trim() : string.Empty;
    }

    private string ValidateText(string value, string field)
    {
        if (value.Contains('\0'))
        {
            ModelState.AddModelError(field, "The field must not contain a null character.");
        }

        var trimmed = value.Trim();
        if (trimmed.Length == 0)
        {
            ModelState.AddModelError(field, "The field must not be blank.");
        }

        return trimmed;
    }

    internal static bool IsValidIdempotencyKey(string key) =>
        key.Length is > 0 and <= MaxIdempotencyKeyLength && key.All(character => character is >= '!' and <= '~');

    private ObjectResult TicketNotFound() => Problem(
        statusCode: StatusCodes.Status404NotFound,
        type: "urn:intranova:support:ticket-not-found",
        title: "Ticket not found");

    private async Task<ActionResult<Ticket>> ChangeAsync(
        Guid id,
        TicketAction action,
        OperatorInfo? target,
        CancellationToken cancellationToken)
    {
        var result = await tickets.ChangeAsync(id, Actor(), action, target, cancellationToken);
        if (result.Outcome == TicketDecisionOutcome.Allowed)
        {
            SupportMetrics.TicketTransitions.WithLabels(action.ToString()).Inc();
        }

        return result.Outcome switch
        {
            TicketDecisionOutcome.Allowed => Ok(result.Ticket),
            TicketDecisionOutcome.NotFound => TicketNotFound(),
            TicketDecisionOutcome.NotAssignee => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                type: "urn:intranova:support:ticket-not-assignee",
                title: "Only the assigned operator can resolve the ticket"),
            TicketDecisionOutcome.AlreadyAssigned => Problem(
                statusCode: StatusCodes.Status409Conflict,
                type: "urn:intranova:support:ticket-already-assigned",
                title: "The ticket is already assigned to this operator"),
            TicketDecisionOutcome.InvalidState => Problem(
                statusCode: StatusCodes.Status409Conflict,
                type: "urn:intranova:support:ticket-invalid-state",
                title: TicketWorkflow.Describe(action)),
            _ => throw new InvalidOperationException("Unknown ticket change outcome.")
        };
    }
}
