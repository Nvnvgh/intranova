using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Npgsql;
using NpgsqlTypes;

namespace IntraNova.Notifications;

/// <summary>A notification for one user (RecipientId) or for everyone with a role (RecipientRole).</summary>
public sealed record NotificationDraft(Guid? RecipientId, string? RecipientRole, string Kind, Guid TicketId, string Message);

public sealed record StoredNotification(Guid Id, NotificationDraft Draft, DateTime CreatedAt);

public sealed record NotificationView(Guid Id, string Kind, Guid TicketId, string Message, DateTime CreatedAt, bool IsRead);

public sealed record NotificationFeed(IReadOnlyList<NotificationView> Items, int UnreadCount);

/// <summary>
/// Notification storage in the intranova_notification schema. WorkerService writes notifications
/// from ticket events; NotificationService reads them for its REST API and SignalR clients.
/// </summary>
public sealed class NotificationStore(NpgsqlDataSource dataSource)
{
    private const string VisibleTo = "(n.recipient_id = @user_id OR n.recipient_role = @role)";

    /// <summary>
    /// Stores the notifications of one event exactly once. Returns an empty list when the event
    /// was already processed (idempotent consumer: the event id is recorded in processed_events).
    /// </summary>
    public async Task<IReadOnlyList<StoredNotification>> SaveAsync(
        Guid eventId,
        string eventType,
        IReadOnlyList<NotificationDraft> drafts,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var inbox = new NpgsqlCommand("""
            INSERT INTO intranova_notification.processed_events (event_id, event_type)
            VALUES (@event_id, @event_type)
            ON CONFLICT DO NOTHING
            """, connection, transaction))
        {
            inbox.Parameters.AddWithValue("event_id", eventId);
            inbox.Parameters.AddWithValue("event_type", eventType);
            if (await inbox.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                return [];
            }
        }

        var stored = new List<StoredNotification>(drafts.Count);
        foreach (var draft in drafts)
        {
            await using var insert = new NpgsqlCommand("""
                INSERT INTO intranova_notification.notifications (id, event_id, recipient_id, recipient_role, kind, ticket_id, message)
                VALUES (@id, @event_id, @recipient_id, @recipient_role, @kind, @ticket_id, @message)
                RETURNING created_at
                """, connection, transaction);
            var id = Guid.NewGuid();
            insert.Parameters.AddWithValue("id", id);
            insert.Parameters.AddWithValue("event_id", eventId);
            insert.Parameters.AddWithValue("recipient_id", NpgsqlDbType.Uuid, (object?)draft.RecipientId ?? DBNull.Value);
            insert.Parameters.AddWithValue("recipient_role", NpgsqlDbType.Text, (object?)draft.RecipientRole ?? DBNull.Value);
            insert.Parameters.AddWithValue("kind", draft.Kind);
            insert.Parameters.AddWithValue("ticket_id", draft.TicketId);
            var message = draft.Message.Length <= 300 ? draft.Message : draft.Message[..300];
            insert.Parameters.AddWithValue("message", message);
            var createdAt = (DateTime)(await insert.ExecuteScalarAsync(cancellationToken))!;
            stored.Add(new StoredNotification(id, draft with { Message = message }, createdAt));
        }

        await transaction.CommitAsync(cancellationToken);
        return stored;
    }

    public async Task<NotificationFeed> ListAsync(Guid userId, string role, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT n.id, n.kind, n.ticket_id, n.message, n.created_at, r.user_id IS NOT NULL
            FROM intranova_notification.notifications n
            LEFT JOIN intranova_notification.notification_reads r ON r.notification_id = n.id AND r.user_id = @user_id
            WHERE {VisibleTo}
            ORDER BY n.created_at DESC, n.id
            LIMIT 50;

            SELECT count(*)::int
            FROM intranova_notification.notifications n
            WHERE {VisibleTo}
              AND NOT EXISTS (SELECT 1 FROM intranova_notification.notification_reads r
                              WHERE r.notification_id = n.id AND r.user_id = @user_id);
            """);
        command.Parameters.AddWithValue("user_id", userId);
        command.Parameters.AddWithValue("role", role);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var items = new List<NotificationView>();
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(new NotificationView(
                reader.GetGuid(0), reader.GetString(1), reader.GetGuid(2), reader.GetString(3), reader.GetDateTime(4), reader.GetBoolean(5)));
        }

        await reader.NextResultAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return new NotificationFeed(items, reader.GetInt32(0));
    }

    /// <summary>Marks one notification (or all when id is null) as read; returns the number of newly read rows.</summary>
    public async Task<int> MarkReadAsync(Guid userId, string role, Guid? id, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"""
            INSERT INTO intranova_notification.notification_reads (notification_id, user_id)
            SELECT n.id, @user_id
            FROM intranova_notification.notifications n
            WHERE {VisibleTo} AND (@id IS NULL OR n.id = @id)
            ON CONFLICT DO NOTHING
            """);
        command.Parameters.AddWithValue("user_id", userId);
        command.Parameters.AddWithValue("role", role);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, (object?)id ?? DBNull.Value);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

public sealed class NotificationSchemaInitializer(NpgsqlDataSource dataSource) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var lockCommand = new NpgsqlCommand("SELECT pg_advisory_xact_lock(76012286687000103)", connection, transaction);
        await lockCommand.ExecuteNonQueryAsync(cancellationToken);

        await using var migration = new NpgsqlCommand("""
            CREATE SCHEMA IF NOT EXISTS intranova_notification;
            CREATE TABLE IF NOT EXISTS intranova_notification.processed_events (
                event_id uuid PRIMARY KEY,
                event_type text NOT NULL,
                processed_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP
            );
            CREATE TABLE IF NOT EXISTS intranova_notification.notifications (
                id uuid PRIMARY KEY,
                event_id uuid NOT NULL REFERENCES intranova_notification.processed_events (event_id),
                recipient_id uuid,
                recipient_role text,
                kind text NOT NULL,
                ticket_id uuid NOT NULL,
                message varchar(300) NOT NULL,
                created_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP,
                CONSTRAINT notifications_has_recipient CHECK (recipient_id IS NOT NULL OR recipient_role IS NOT NULL)
            );
            CREATE INDEX IF NOT EXISTS notifications_recipient_idx
                ON intranova_notification.notifications (recipient_id, created_at DESC);
            CREATE INDEX IF NOT EXISTS notifications_role_idx
                ON intranova_notification.notifications (recipient_role, created_at DESC);
            CREATE TABLE IF NOT EXISTS intranova_notification.notification_reads (
                notification_id uuid NOT NULL REFERENCES intranova_notification.notifications (id) ON DELETE CASCADE,
                user_id uuid NOT NULL,
                read_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP,
                PRIMARY KEY (notification_id, user_id)
            );
            """, connection, transaction);
        await migration.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed class NotificationDatabaseHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var command = dataSource.CreateCommand("SELECT 1 FROM intranova_notification.notification_reads LIMIT 0");
            await command.ExecuteNonQueryAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (NpgsqlException)
        {
            return HealthCheckResult.Unhealthy("The NotificationService database is unavailable.");
        }
    }
}
