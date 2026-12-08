using IntraNova.Messaging;
using Npgsql;
using NpgsqlTypes;
using SupportService.Outbox;

namespace SupportService;

public sealed class TicketStore(NpgsqlDataSource dataSource)
{
    private const string Columns =
        "id, title, description, priority, status, author_id, author_name, assignee_id, assignee_name, " +
        "created_at, updated_at, due_at, resolved_at";

    private const string SelectById = $"SELECT {Columns} FROM intranova_support.tickets WHERE id = @id";

    internal async Task<(Ticket Ticket, bool Created)> CreateAsync(
        string title,
        string description,
        string priority,
        TicketActor author,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // A repeated request with the same Idempotency-Key returns the first ticket instead of a duplicate.
        const string sql = $"""
            INSERT INTO intranova_support.tickets
                (id, title, description, priority, status, author_id, author_name, created_at, updated_at, due_at, idempotency_key)
            VALUES
                (@id, @title, @description, @priority, @status, @author_id, @author_name, @now, @now, @due_at, @idempotency_key)
            ON CONFLICT (author_id, idempotency_key) WHERE idempotency_key IS NOT NULL DO NOTHING
            RETURNING {Columns}
            """;

        var now = DateTime.UtcNow;
        await using var insert = new NpgsqlCommand(sql, connection, transaction);
        insert.Parameters.AddWithValue("id", Guid.NewGuid());
        insert.Parameters.AddWithValue("title", title);
        insert.Parameters.AddWithValue("description", description);
        insert.Parameters.AddWithValue("priority", priority);
        insert.Parameters.AddWithValue("status", TicketStatuses.New);
        insert.Parameters.AddWithValue("author_id", author.Id);
        insert.Parameters.AddWithValue("author_name", author.Name);
        insert.Parameters.AddWithValue("now", now);
        insert.Parameters.AddWithValue("due_at", TicketSla.CalculateDueAt(now, priority));
        insert.Parameters.AddWithValue("idempotency_key", NpgsqlDbType.Varchar, (object?)idempotencyKey ?? DBNull.Value);

        var ticket = await ReadSingleAsync(insert, cancellationToken);
        if (ticket is null)
        {
            await using var existing = new NpgsqlCommand(
                $"SELECT {Columns} FROM intranova_support.tickets WHERE author_id = @author_id AND idempotency_key = @key",
                connection,
                transaction);
            existing.Parameters.AddWithValue("author_id", author.Id);
            existing.Parameters.AddWithValue("key", idempotencyKey!);
            var duplicate = await ReadSingleAsync(existing, cancellationToken)
                ?? throw new InvalidOperationException("The idempotent ticket was not found.");
            await transaction.CommitAsync(cancellationToken);
            return (duplicate, false);
        }

        await AddHistoryAsync(connection, transaction, ticket, "Create", author, null, null, cancellationToken);
        await OutboxWriter.EnqueueAsync(connection, transaction, Guid.NewGuid(), eventId => new TicketCreated(
            eventId,
            ticket.Id,
            ticket.AuthorId,
            DateTime.SpecifyKind(ticket.CreatedAt, DateTimeKind.Utc),
            ticket.Title,
            ticket.Priority,
            DateTime.SpecifyKind(ticket.DueAt, DateTimeKind.Utc)), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (ticket, true);
    }

    internal async Task<List<Ticket>> ListAsync(TicketListFilter filter, CancellationToken cancellationToken)
    {
        const string sql = $"""
            SELECT {Columns}
            FROM intranova_support.tickets
            WHERE (@author_id IS NULL OR author_id = @author_id)
              AND (@assignee_id IS NULL OR assignee_id = @assignee_id)
              AND (@status IS NULL OR status = @status)
              AND (NOT @overdue OR (status IN ('New', 'InProgress') AND due_at < statement_timestamp()))
            ORDER BY created_at DESC, id
            LIMIT 500
            """;

        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("author_id", NpgsqlDbType.Uuid, (object?)filter.AuthorId ?? DBNull.Value);
        command.Parameters.AddWithValue("assignee_id", NpgsqlDbType.Uuid, (object?)filter.AssigneeId ?? DBNull.Value);
        command.Parameters.AddWithValue("status", NpgsqlDbType.Text, (object?)filter.Status ?? DBNull.Value);
        command.Parameters.AddWithValue("overdue", filter.OverdueOnly);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tickets = new List<Ticket>();
        while (await reader.ReadAsync(cancellationToken))
        {
            tickets.Add(ReadTicket(reader));
        }

        return tickets;
    }

    internal async Task<Ticket?> GetAsync(Guid id, Guid? authorId, CancellationToken cancellationToken)
    {
        const string sql = $"{SelectById} AND (@author_id IS NULL OR author_id = @author_id)";

        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("author_id", NpgsqlDbType.Uuid, (object?)authorId ?? DBNull.Value);
        return await ReadSingleAsync(command, cancellationToken);
    }

    internal async Task<TicketChangeResult> ChangeAsync(
        Guid id,
        TicketActor actor,
        TicketAction action,
        OperatorInfo? target,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Lock before reading so concurrent requests check the latest committed state.
        var current = await LockAsync(connection, transaction, id, cancellationToken);
        if (current is null)
        {
            return new TicketChangeResult(TicketDecisionOutcome.NotFound);
        }

        var decision = TicketWorkflow.Decide(current.Status, current.AuthorId, current.AssigneeId, action, actor, target?.Id);
        if (!decision.IsAllowed)
        {
            return new TicketChangeResult(decision.Outcome);
        }

        var assigneeName = action switch
        {
            TicketAction.Take => actor.Name,
            TicketAction.Assign => target!.Username,
            _ => current.AssigneeName
        };

        const string updateSql = $"""
            UPDATE intranova_support.tickets
            SET status = @status,
                assignee_id = @assignee_id,
                assignee_name = @assignee_name,
                resolved_at = CASE
                    WHEN @status = 'Resolved' THEN statement_timestamp()
                    WHEN @status = 'Closed' THEN resolved_at
                    ELSE NULL END,
                updated_at = GREATEST(updated_at, statement_timestamp())
            WHERE id = @id
            RETURNING {Columns}
            """;

        await using var update = new NpgsqlCommand(updateSql, connection, transaction);
        update.Parameters.AddWithValue("id", id);
        update.Parameters.AddWithValue("status", decision.NewStatus!);
        update.Parameters.AddWithValue("assignee_id", NpgsqlDbType.Uuid, (object?)decision.NewAssigneeId ?? DBNull.Value);
        update.Parameters.AddWithValue("assignee_name", NpgsqlDbType.Varchar, (object?)assigneeName ?? DBNull.Value);
        var ticket = await ReadSingleAsync(update, cancellationToken)
            ?? throw new InvalidOperationException("The updated ticket was not returned.");

        await AddHistoryAsync(connection, transaction, ticket, action.ToString(), actor, current.Status, null, cancellationToken);
        await OutboxWriter.EnqueueAsync(connection, transaction, Guid.NewGuid(), eventId => new TicketStatusChanged(
            eventId,
            ticket.Id,
            ticket.AuthorId,
            ticket.Title,
            action.ToString(),
            current.Status,
            ticket.Status,
            ticket.AssigneeId,
            actor.Id,
            DateTimeOffset.UtcNow), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new TicketChangeResult(TicketDecisionOutcome.Allowed, ticket);
    }

    internal async Task<TicketChangeResult> ChangeDeadlineAsync(
        Guid id,
        TicketActor actor,
        string priority,
        DateTimeOffset? explicitDueAt,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var current = await LockAsync(connection, transaction, id, cancellationToken);
        if (current is null)
        {
            return new TicketChangeResult(TicketDecisionOutcome.NotFound);
        }

        if (!TicketStatuses.IsOpen(current.Status))
        {
            return new TicketChangeResult(TicketDecisionOutcome.InvalidState);
        }

        var dueAt = explicitDueAt?.UtcDateTime ?? TicketSla.CalculateDueAt(current.CreatedAt, priority);
        const string updateSql = $"""
            UPDATE intranova_support.tickets
            SET priority = @priority,
                due_at = @due_at,
                overdue_notified_at = NULL,
                updated_at = GREATEST(updated_at, statement_timestamp())
            WHERE id = @id
            RETURNING {Columns}
            """;

        await using var update = new NpgsqlCommand(updateSql, connection, transaction);
        update.Parameters.AddWithValue("id", id);
        update.Parameters.AddWithValue("priority", priority);
        update.Parameters.AddWithValue("due_at", dueAt);
        var ticket = await ReadSingleAsync(update, cancellationToken)
            ?? throw new InvalidOperationException("The updated ticket was not returned.");

        var note = $"{priority}, due {dueAt:yyyy-MM-dd HH:mm} UTC";
        await AddHistoryAsync(connection, transaction, ticket, "Deadline", actor, current.Status, note, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new TicketChangeResult(TicketDecisionOutcome.Allowed, ticket);
    }

    internal async Task<List<TicketHistoryEntry>> GetHistoryAsync(Guid ticketId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id, ticket_id, action, actor_id, actor_name, from_status, to_status, assignee_id, assignee_name, note, created_at
            FROM intranova_support.ticket_history
            WHERE ticket_id = @ticket_id
            ORDER BY id
            """);
        command.Parameters.AddWithValue("ticket_id", ticketId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var entries = new List<TicketHistoryEntry>();
        while (await reader.ReadAsync(cancellationToken))
        {
            entries.Add(new TicketHistoryEntry(
                reader.GetInt64(0),
                reader.GetGuid(1),
                reader.GetString(2),
                reader.GetGuid(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetGuid(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.GetDateTime(10)));
        }

        return entries;
    }

    internal async Task<List<TicketComment>> GetCommentsAsync(Guid ticketId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id, ticket_id, author_id, author_name, author_role, body, created_at
            FROM intranova_support.ticket_comments
            WHERE ticket_id = @ticket_id
            ORDER BY created_at, id
            """);
        command.Parameters.AddWithValue("ticket_id", ticketId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var comments = new List<TicketComment>();
        while (await reader.ReadAsync(cancellationToken))
        {
            comments.Add(ReadComment(reader));
        }

        return comments;
    }

    internal async Task<TicketComment> AddCommentAsync(Guid ticketId, TicketActor actor, string body, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO intranova_support.ticket_comments (id, ticket_id, author_id, author_name, author_role, body)
            VALUES (@id, @ticket_id, @author_id, @author_name, @author_role, @body)
            RETURNING id, ticket_id, author_id, author_name, author_role, body, created_at
            """);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("ticket_id", ticketId);
        command.Parameters.AddWithValue("author_id", actor.Id);
        command.Parameters.AddWithValue("author_name", actor.Name);
        command.Parameters.AddWithValue("author_role", actor.IsOperator ? "Operator" : "Employee");
        command.Parameters.AddWithValue("body", body);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return ReadComment(reader);
    }

    private static async Task<Ticket?> LockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid id,
        CancellationToken cancellationToken)
    {
        await using var select = new NpgsqlCommand(SelectById + " FOR UPDATE", connection, transaction);
        select.Parameters.AddWithValue("id", id);
        return await ReadSingleAsync(select, cancellationToken);
    }

    private static async Task AddHistoryAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Ticket ticket,
        string action,
        TicketActor actor,
        string? fromStatus,
        string? note,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO intranova_support.ticket_history
                (ticket_id, action, actor_id, actor_name, from_status, to_status, assignee_id, assignee_name, note)
            VALUES
                (@ticket_id, @action, @actor_id, @actor_name, @from_status, @to_status, @assignee_id, @assignee_name, @note)
            """, connection, transaction);
        command.Parameters.AddWithValue("ticket_id", ticket.Id);
        command.Parameters.AddWithValue("action", action);
        command.Parameters.AddWithValue("actor_id", actor.Id);
        command.Parameters.AddWithValue("actor_name", NpgsqlDbType.Varchar, string.IsNullOrEmpty(actor.Name) ? DBNull.Value : actor.Name);
        command.Parameters.AddWithValue("from_status", NpgsqlDbType.Text, (object?)fromStatus ?? DBNull.Value);
        command.Parameters.AddWithValue("to_status", ticket.Status);
        command.Parameters.AddWithValue("assignee_id", NpgsqlDbType.Uuid, (object?)ticket.AssigneeId ?? DBNull.Value);
        command.Parameters.AddWithValue("assignee_name", NpgsqlDbType.Varchar, (object?)ticket.AssigneeName ?? DBNull.Value);
        command.Parameters.AddWithValue("note", NpgsqlDbType.Varchar, (object?)note ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<Ticket?> ReadSingleAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadTicket(reader) : null;
    }

    private static Ticket ReadTicket(NpgsqlDataReader reader) => new(
        reader.GetGuid(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetString(4),
        reader.GetGuid(5),
        reader.IsDBNull(6) ? null : reader.GetString(6),
        reader.IsDBNull(7) ? null : reader.GetGuid(7),
        reader.IsDBNull(8) ? null : reader.GetString(8),
        reader.GetDateTime(9),
        reader.GetDateTime(10),
        reader.GetDateTime(11),
        reader.IsDBNull(12) ? null : reader.GetDateTime(12));

    private static TicketComment ReadComment(NpgsqlDataReader reader) => new(
        reader.GetGuid(0),
        reader.GetGuid(1),
        reader.GetGuid(2),
        reader.GetString(3),
        reader.GetString(4),
        reader.GetString(5),
        reader.GetDateTime(6));
}

internal sealed record TicketListFilter(Guid? AuthorId, Guid? AssigneeId, string? Status, bool OverdueOnly);

internal readonly record struct TicketChangeResult(TicketDecisionOutcome Outcome, Ticket? Ticket = null);
