using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace SupportService;

internal sealed class SupportSchemaInitializer(NpgsqlDataSource dataSource) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Serialize schema creation when replicas start at the same time.
        await using var lockCommand = new NpgsqlCommand("SELECT pg_advisory_xact_lock(76012286687000102)", connection, transaction);
        await lockCommand.ExecuteNonQueryAsync(cancellationToken);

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
                updated_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP,
                CONSTRAINT tickets_valid_state CHECK (
                    (status = 'New' AND assignee_id IS NULL)
                    OR (status IN ('InProgress', 'Resolved') AND assignee_id IS NOT NULL)
                )
            );
            CREATE INDEX IF NOT EXISTS tickets_author_created_idx
                ON intranova_support.tickets (author_id, created_at DESC, id);
            CREATE INDEX IF NOT EXISTS tickets_created_idx
                ON intranova_support.tickets (created_at DESC, id);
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
        await using var command = dataSource.CreateCommand("SELECT 1 FROM intranova_support.tickets LIMIT 0");
        await command.ExecuteNonQueryAsync(cancellationToken);
        return HealthCheckResult.Healthy();
    }
}
