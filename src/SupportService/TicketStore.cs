using Npgsql;
using NpgsqlTypes;

namespace SupportService;

public sealed class TicketStore(NpgsqlDataSource dataSource)
{
    private const string Columns = "id, title, description, author_id, assignee_id, status, created_at, updated_at";
    private const string SelectById = $"SELECT {Columns} FROM intranova_support.tickets WHERE id = @id";

    internal async Task<Ticket> CreateAsync(string title, string description, Guid authorId, CancellationToken cancellationToken)
    {
        const string sql = $"""
            INSERT INTO intranova_support.tickets (id, title, description, author_id, status)
            VALUES (@id, @title, @description, @author_id, @status)
            RETURNING {Columns}
            """;

        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("title", title);
        command.Parameters.AddWithValue("description", description);
        command.Parameters.AddWithValue("author_id", authorId);
        command.Parameters.AddWithValue("status", TicketStatuses.New);

        return await ReadSingleAsync(command, cancellationToken)
            ?? throw new InvalidOperationException("The inserted ticket was not returned.");
    }

    internal async Task<List<Ticket>> ListAsync(Guid? authorId, CancellationToken cancellationToken)
    {
        const string sql = $"""
            SELECT {Columns}
            FROM intranova_support.tickets
            WHERE @author_id IS NULL OR author_id = @author_id
            ORDER BY created_at DESC, id
            """;

        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("author_id", NpgsqlDbType.Uuid, (object?)authorId ?? DBNull.Value);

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

    internal async Task<TicketChangeResult> ChangeAsync(Guid id, Guid operatorId, TicketChange change, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Lock before reading so concurrent requests check the latest committed state.
        await using var select = new NpgsqlCommand(SelectById + " FOR UPDATE", connection, transaction);
        select.Parameters.AddWithValue("id", id);
        var current = await ReadSingleAsync(select, cancellationToken);
        if (current is null)
        {
            return new TicketChangeResult(TicketChangeOutcome.NotFound);
        }

        var (requiredStatus, newStatus) = change switch
        {
            TicketChange.Take => (TicketStatuses.New, TicketStatuses.InProgress),
            TicketChange.Resolve => (TicketStatuses.InProgress, TicketStatuses.Resolved),
            _ => throw new ArgumentOutOfRangeException(nameof(change))
        };

        if (change == TicketChange.Resolve && current.AssigneeId is { } assigneeId && assigneeId != operatorId)
        {
            return new TicketChangeResult(TicketChangeOutcome.NotAssignee);
        }

        if (current.Status != requiredStatus)
        {
            return new TicketChangeResult(TicketChangeOutcome.InvalidState);
        }

        const string updateSql = $"""
            UPDATE intranova_support.tickets
            SET status = @status, assignee_id = @assignee_id, updated_at = GREATEST(updated_at, statement_timestamp())
            WHERE id = @id
            RETURNING {Columns}
            """;

        await using var update = new NpgsqlCommand(updateSql, connection, transaction);
        update.Parameters.AddWithValue("id", id);
        update.Parameters.AddWithValue("assignee_id", operatorId);
        update.Parameters.AddWithValue("status", newStatus);
        var ticket = await ReadSingleAsync(update, cancellationToken)
            ?? throw new InvalidOperationException("The updated ticket was not returned.");

        await transaction.CommitAsync(cancellationToken);
        return new TicketChangeResult(TicketChangeOutcome.Updated, ticket);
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
        reader.GetGuid(3),
        reader.IsDBNull(4) ? null : reader.GetGuid(4),
        reader.GetString(5),
        reader.GetDateTime(6),
        reader.GetDateTime(7));
}

internal enum TicketChange
{
    Take,
    Resolve
}

internal enum TicketChangeOutcome
{
    NotFound,
    NotAssignee,
    InvalidState,
    Updated
}

internal readonly record struct TicketChangeResult(TicketChangeOutcome Outcome, Ticket? Ticket = null);
