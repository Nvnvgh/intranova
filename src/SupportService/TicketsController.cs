using IntraNova.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace SupportService;

[ApiController]
[Route("api/tickets")]
[Authorize(Roles = IntraNovaAuth.Employee + "," + IntraNovaAuth.Operator)]
public sealed class TicketsController(TicketStore tickets) : ControllerBase
{
    [HttpPost]
    [Authorize(Roles = IntraNovaAuth.Employee)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    public async Task<ActionResult<Ticket>> Create(CreateTicketRequest request, CancellationToken cancellationToken)
    {
        ValidateText(request.Title, nameof(request.Title));
        ValidateText(request.Description, nameof(request.Description));
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var ticket = await tickets.CreateAsync(request.Title.Trim(), request.Description.Trim(), User.GetUserId(), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = ticket.Id }, ticket);
    }

    [HttpGet]
    public async Task<ActionResult<List<Ticket>>> List(CancellationToken cancellationToken)
    {
        return await tickets.ListAsync(AuthorFilter(), cancellationToken);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<Ticket>> Get(Guid id, CancellationToken cancellationToken)
    {
        var ticket = await tickets.GetAsync(id, AuthorFilter(), cancellationToken);
        return ticket is null ? TicketNotFound() : Ok(ticket);
    }

    [HttpPost("{id:guid}/take")]
    [Authorize(Roles = IntraNovaAuth.Operator)]
    public Task<ActionResult<Ticket>> Take(Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(id, TicketChange.Take, cancellationToken);

    [HttpPatch("{id:guid}/status")]
    [Authorize(Roles = IntraNovaAuth.Operator)]
    public async Task<ActionResult<Ticket>> ChangeStatus(Guid id, ChangeTicketStatusRequest request, CancellationToken cancellationToken)
    {
        if (request.Status != TicketStatuses.Resolved)
        {
            ModelState.AddModelError(nameof(request.Status), "The status must be Resolved.");
            return ValidationProblem(ModelState);
        }

        return await ChangeAsync(id, TicketChange.Resolve, cancellationToken);
    }

    private Guid? AuthorFilter() => User.IsInRole(IntraNovaAuth.Operator) ? null : User.GetUserId();

    private void ValidateText(string value, string field)
    {
        if (value.Contains('\0'))
        {
            ModelState.AddModelError(field, "The field must not contain a null character.");
        }
    }

    private ObjectResult TicketNotFound() => Problem(
        statusCode: StatusCodes.Status404NotFound,
        type: "urn:intranova:support:ticket-not-found",
        title: "Ticket not found");

    private async Task<ActionResult<Ticket>> ChangeAsync(Guid id, TicketChange change, CancellationToken cancellationToken)
    {
        var result = await tickets.ChangeAsync(id, User.GetUserId(), change, cancellationToken);
        return result.Outcome switch
        {
            TicketChangeOutcome.Updated => Ok(result.Ticket),
            TicketChangeOutcome.NotFound => TicketNotFound(),
            TicketChangeOutcome.NotAssignee => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                type: "urn:intranova:support:ticket-not-assignee",
                title: "Only the assigned operator can resolve the ticket"),
            TicketChangeOutcome.InvalidState => Problem(
                statusCode: StatusCodes.Status409Conflict,
                type: "urn:intranova:support:ticket-invalid-state",
                title: change == TicketChange.Take
                    ? "Only a new ticket can be taken"
                    : "Only a ticket in progress can be resolved"),
            _ => throw new InvalidOperationException("Unknown ticket change outcome.")
        };
    }
}
