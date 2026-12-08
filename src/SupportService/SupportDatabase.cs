using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace SupportService;

internal sealed class SupportSchemaInitializer(NpgsqlDataSource dataSource) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using var lockCommand = new NpgsqlCommand("SELECT pg_advisory_xact_lock(76012286687000102)", connection, transaction);
        await lockCommand.ExecuteNonQueryAsync(cancellationToken);

        // Idempotent migrations: each statement can run again on an existing Sprint 2 database.
        const string sql = """
            CREATE SCHEMA IF NOT EXISTS intranova_support;
            CREATE TABLE IF NOT EXISTS intranova_support.tickets (
                id uuid PRIMARY KEY,
                title varchar(160) NOT NULL,
                description varchar(4000) NOT NULL,
                author_id uuid NOT NULL,
                assignee_id uuid,
                status text NOT NULL,
                created_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP,
                updated_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP
            );

            ALTER TABLE intranova_support.tickets
                ADD COLUMN IF NOT EXISTS priority text NOT NULL DEFAULT 'Normal',
                ADD COLUMN IF NOT EXISTS due_at timestamptz,
                ADD COLUMN IF NOT EXISTS resolved_at timestamptz,
                ADD COLUMN IF NOT EXISTS author_name varchar(50),
                ADD COLUMN IF NOT EXISTS assignee_name varchar(50),
                ADD COLUMN IF NOT EXISTS idempotency_key varchar(100),
                ADD COLUMN IF NOT EXISTS overdue_notified_at timestamptz;
            UPDATE intranova_support.tickets SET due_at = created_at + interval '3 days' WHERE due_at IS NULL;
            ALTER TABLE intranova_support.tickets ALTER COLUMN due_at SET NOT NULL;

            ALTER TABLE intranova_support.tickets DROP CONSTRAINT IF EXISTS tickets_valid_state;
            ALTER TABLE intranova_support.tickets ADD CONSTRAINT tickets_valid_state CHECK (
                (status = 'New' AND assignee_id IS NULL)
                OR (status IN ('InProgress', 'Resolved', 'Closed') AND assignee_id IS NOT NULL)
            );
            ALTER TABLE intranova_support.tickets DROP CONSTRAINT IF EXISTS tickets_valid_priority;
            ALTER TABLE intranova_support.tickets ADD CONSTRAINT tickets_valid_priority
                CHECK (priority IN ('Low', 'Normal', 'High', 'Critical'));

            CREATE INDEX IF NOT EXISTS tickets_author_created_idx
                ON intranova_support.tickets (author_id, created_at DESC, id);
            CREATE INDEX IF NOT EXISTS tickets_created_idx
                ON intranova_support.tickets (created_at DESC, id);
            CREATE INDEX IF NOT EXISTS tickets_open_due_idx
                ON intranova_support.tickets (due_at) WHERE status IN ('New', 'InProgress');
            CREATE UNIQUE INDEX IF NOT EXISTS tickets_idempotency_idx
                ON intranova_support.tickets (author_id, idempotency_key) WHERE idempotency_key IS NOT NULL;

            CREATE TABLE IF NOT EXISTS intranova_support.ticket_history (
                id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                ticket_id uuid NOT NULL REFERENCES intranova_support.tickets (id) ON DELETE CASCADE,
                action text NOT NULL,
                actor_id uuid NOT NULL,
                actor_name varchar(50),
                from_status text,
                to_status text NOT NULL,
                assignee_id uuid,
                assignee_name varchar(50),
                note varchar(200),
                created_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP
            );
            CREATE INDEX IF NOT EXISTS ticket_history_ticket_idx
                ON intranova_support.ticket_history (ticket_id, id);

            CREATE TABLE IF NOT EXISTS intranova_support.ticket_comments (
                id uuid PRIMARY KEY,
                ticket_id uuid NOT NULL REFERENCES intranova_support.tickets (id) ON DELETE CASCADE,
                author_id uuid NOT NULL,
                author_name varchar(50) NOT NULL,
                author_role text NOT NULL,
                body varchar(2000) NOT NULL,
                created_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP
            );
            CREATE INDEX IF NOT EXISTS ticket_comments_ticket_idx
                ON intranova_support.ticket_comments (ticket_id, created_at, id);

            CREATE TABLE IF NOT EXISTS intranova_support.outbox_messages (
                id uuid PRIMARY KEY,
                message_type text NOT NULL,
                payload jsonb NOT NULL,
                occurred_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP,
                published_at timestamptz,
                attempts integer NOT NULL DEFAULT 0,
                next_attempt_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP,
                last_error varchar(500)
            );
            -- Lease-based dispatch state: status, attempts, owner and lease expiry, last update.
            ALTER TABLE intranova_support.outbox_messages
                ADD COLUMN IF NOT EXISTS status text NOT NULL DEFAULT 'Pending',
                ADD COLUMN IF NOT EXISTS locked_by varchar(100),
                ADD COLUMN IF NOT EXISTS locked_until timestamptz,
                ADD COLUMN IF NOT EXISTS updated_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP,
                ADD COLUMN IF NOT EXISTS correlation_id uuid,
                ADD COLUMN IF NOT EXISTS trace_parent varchar(100);
            UPDATE intranova_support.outbox_messages SET status = 'Published'
                WHERE published_at IS NOT NULL AND status <> 'Published';
            ALTER TABLE intranova_support.outbox_messages DROP CONSTRAINT IF EXISTS outbox_valid_status;
            ALTER TABLE intranova_support.outbox_messages ADD CONSTRAINT outbox_valid_status
                CHECK (status IN ('Pending', 'Processing', 'Published', 'Dead'));
            DROP INDEX IF EXISTS intranova_support.outbox_pending_idx;
            CREATE INDEX IF NOT EXISTS outbox_dispatch_idx
                ON intranova_support.outbox_messages (status, next_attempt_at, occurred_at)
                WHERE status IN ('Pending', 'Processing');
            """;

        await using var migration = new NpgsqlCommand(sql, connection, transaction);
        await migration.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

internal sealed class SupportDatabaseHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var command = dataSource.CreateCommand("SELECT 1 FROM intranova_support.outbox_messages LIMIT 0");
            await command.ExecuteNonQueryAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (NpgsqlException)
        {
            return HealthCheckResult.Unhealthy("The SupportService database is unavailable.");
        }
    }
}
