using Npgsql;

namespace WorkerService.Jobs;

/// <summary>
/// Every 15 seconds publishes backlog gauges to Prometheus: intranova_tasks_pending_total by queue,
/// dead outbox messages and open tickets by status. It runs on every replica (no lease) so each
/// replica's /metrics stays current.
/// </summary>
public sealed partial class PendingTasksMetricsJob(NpgsqlDataSource dataSource, ILogger<PendingTasksMetricsJob> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RefreshAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                LogRefreshFailed(logger, exception);
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    internal async Task RefreshAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT
                (SELECT count(*) FROM intranova_support.outbox_messages WHERE status IN ('Pending', 'Processing'))::int,
                (SELECT count(*) FROM intranova_support.outbox_messages WHERE status = 'Dead')::int,
                (SELECT count(*) FROM intranova_support.tickets WHERE status = 'New')::int,
                (SELECT count(*) FROM intranova_support.tickets
                    WHERE status IN ('New', 'InProgress') AND due_at < statement_timestamp())::int,
                (SELECT count(*) FROM intranova_support.tickets WHERE status = 'InProgress')::int,
                (SELECT count(*) FROM intranova_support.tickets WHERE status = 'Resolved')::int
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);

        WorkerMetrics.TasksPending.WithLabels("outbox").Set(reader.GetInt32(0));
        WorkerMetrics.OutboxDead.Set(reader.GetInt32(1));
        WorkerMetrics.TasksPending.WithLabels("tickets_unassigned").Set(reader.GetInt32(2));
        WorkerMetrics.TasksPending.WithLabels("tickets_overdue").Set(reader.GetInt32(3));
        WorkerMetrics.OpenTickets.WithLabels("New").Set(reader.GetInt32(2));
        WorkerMetrics.OpenTickets.WithLabels("InProgress").Set(reader.GetInt32(4));
        WorkerMetrics.OpenTickets.WithLabels("Resolved").Set(reader.GetInt32(5));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not refresh the backlog metrics; SupportService may not have created its schema yet")]
    private static partial void LogRefreshFailed(ILogger logger, Exception exception);
}
