using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using NpgsqlTypes;

namespace WorkerService.Jobs;

public sealed record JobState(
    string Name,
    string Status,
    string? LockedBy,
    DateTime? LockedUntil,
    int Attempts,
    DateTime NextRunAt,
    DateTime? LastStartedAt,
    DateTime? LastFinishedAt,
    int? LastDurationMs,
    int? LastProcessed,
    string? LastError,
    DateTime UpdatedAt);

/// <summary>
/// Lease-based mutual exclusion for periodic jobs. A replica may run a job only after it sets itself as
/// locked_by with a locked_until in the future; a crashed replica's lease expires and another one takes over.
/// Every row also records status, attempts and timing, so the job state is visible in GET /api/jobs.
/// </summary>
public sealed class JobLeaseStore(NpgsqlDataSource dataSource)
{
    private const string Columns =
        "name, status, locked_by, locked_until, attempts, next_run_at, last_started_at, last_finished_at, " +
        "last_duration_ms, last_processed, last_error, updated_at";

    public async Task EnsureAsync(string name, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO intranova_worker.jobs (name) VALUES (@name) ON CONFLICT (name) DO NOTHING
            """);
        command.Parameters.AddWithValue("name", name);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Takes the lease when the job is due and nobody else holds an unexpired lease.
    /// Returns the number of consecutive failed runs, or null when the lease was not acquired.
    /// </summary>
    public async Task<int?> TryAcquireAsync(string name, string owner, TimeSpan lease, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE intranova_worker.jobs
            SET status = 'Running', locked_by = @owner, locked_until = statement_timestamp() + @lease,
                last_started_at = statement_timestamp(), updated_at = statement_timestamp()
            WHERE name = @name
              AND next_run_at <= statement_timestamp()
              AND (locked_until IS NULL OR locked_until < statement_timestamp())
            RETURNING attempts
            """);
        command.Parameters.AddWithValue("name", name);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("lease", lease);
        return await command.ExecuteScalarAsync(cancellationToken) is int attempts ? attempts : null;
    }

    /// <summary>Releases the lease after a successful run and schedules the next one.</summary>
    public async Task<bool> CompleteAsync(
        string name, string owner, TimeSpan duration, int processed, TimeSpan interval, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE intranova_worker.jobs
            SET status = 'Idle', locked_by = NULL, locked_until = NULL, attempts = 0,
                next_run_at = statement_timestamp() + @interval, last_finished_at = statement_timestamp(),
                last_duration_ms = @duration_ms, last_processed = @processed, last_error = NULL,
                updated_at = statement_timestamp()
            WHERE name = @name AND locked_by = @owner
            """);
        command.Parameters.AddWithValue("name", name);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("interval", interval);
        command.Parameters.AddWithValue("duration_ms", (int)Math.Min(int.MaxValue, duration.TotalMilliseconds));
        command.Parameters.AddWithValue("processed", processed);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    /// <summary>Releases the lease after a failure and retries later with backoff.</summary>
    public async Task FailAsync(
        string name, string owner, TimeSpan duration, string error, TimeSpan retryDelay, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE intranova_worker.jobs
            SET status = 'Failed', locked_by = NULL, locked_until = NULL, attempts = attempts + 1,
                next_run_at = statement_timestamp() + @delay, last_finished_at = statement_timestamp(),
                last_duration_ms = @duration_ms, last_error = @error, updated_at = statement_timestamp()
            WHERE name = @name AND locked_by = @owner
            """);
        command.Parameters.AddWithValue("name", name);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("delay", retryDelay);
        command.Parameters.AddWithValue("duration_ms", (int)Math.Min(int.MaxValue, duration.TotalMilliseconds));
        command.Parameters.AddWithValue("error", NpgsqlDbType.Varchar, error.Length <= 500 ? error : error[..500]);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<List<JobState>> ListAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"SELECT {Columns} FROM intranova_worker.jobs ORDER BY name");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var jobs = new List<JobState>();
        while (await reader.ReadAsync(cancellationToken))
        {
            jobs.Add(new JobState(
                reader.GetString(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetDateTime(3),
                reader.GetInt32(4),
                reader.GetDateTime(5),
                reader.IsDBNull(6) ? null : reader.GetDateTime(6),
                reader.IsDBNull(7) ? null : reader.GetDateTime(7),
                reader.IsDBNull(8) ? null : reader.GetInt32(8),
                reader.IsDBNull(9) ? null : reader.GetInt32(9),
                reader.IsDBNull(10) ? null : reader.GetString(10),
                reader.GetDateTime(11)));
        }

        return jobs;
    }

}

/// <summary>Retry timing for failed job runs: 5, 10, 20 … seconds, capped at five minutes and never shorter than the interval.</summary>
public static class JobSchedule
{
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(5);

    public static TimeSpan RetryDelay(int failedAttempts, TimeSpan interval)
    {
        var exponent = Math.Clamp(failedAttempts - 1, 0, 10);
        var backoff = TimeSpan.FromSeconds(5 * Math.Pow(2, exponent));
        var capped = backoff < MaxRetryDelay ? backoff : MaxRetryDelay;
        return capped > interval ? capped : interval;
    }
}

internal sealed class WorkerSchemaInitializer(NpgsqlDataSource dataSource) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var lockCommand = new NpgsqlCommand("SELECT pg_advisory_xact_lock(76012286687000104)", connection, transaction);
        await lockCommand.ExecuteNonQueryAsync(cancellationToken);

        await using var migration = new NpgsqlCommand("""
            CREATE SCHEMA IF NOT EXISTS intranova_worker;
            CREATE TABLE IF NOT EXISTS intranova_worker.jobs (
                name varchar(100) PRIMARY KEY,
                status text NOT NULL DEFAULT 'Idle' CHECK (status IN ('Idle', 'Running', 'Failed')),
                locked_by varchar(100),
                locked_until timestamptz,
                attempts integer NOT NULL DEFAULT 0,
                next_run_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP,
                last_started_at timestamptz,
                last_finished_at timestamptz,
                last_duration_ms integer,
                last_processed integer,
                last_error varchar(500),
                updated_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP
            );
            """, connection, transaction);
        await migration.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

internal sealed class WorkerDatabaseHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var command = dataSource.CreateCommand("SELECT 1 FROM intranova_worker.jobs LIMIT 0");
            await command.ExecuteNonQueryAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (NpgsqlException)
        {
            return HealthCheckResult.Unhealthy("The WorkerService database is unavailable.");
        }
    }
}
