using IntraNova.Messaging;
using Npgsql;
using SupportService.Outbox;

namespace SupportService;

/// <summary>
/// Background worker for deadline control: finds open tickets past their deadline and enqueues one
/// TicketOverdue event per deadline. overdue_notified_at makes the check idempotent across replicas.
/// </summary>
internal sealed partial class SlaMonitor(
    NpgsqlDataSource dataSource,
    IConfiguration configuration,
    ILogger<SlaMonitor> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Support:SlaCheckIntervalSeconds", 30), 1, 3600));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var found = await CheckAsync(stoppingToken);
                if (found > 0)
                {
                    LogOverdue(logger, found);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                LogCheckFailed(logger, exception);
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    internal async Task<int> CheckAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var overdue = new List<(Guid Id, string Title, Guid AuthorId, Guid? AssigneeId, DateTime DueAt)>();
        await using (var command = new NpgsqlCommand("""
            UPDATE intranova_support.tickets
            SET overdue_notified_at = statement_timestamp()
            WHERE status IN ('New', 'InProgress')
              AND due_at < statement_timestamp()
              AND overdue_notified_at IS NULL
            RETURNING id, title, author_id, assignee_id, due_at
            """, connection, transaction))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                overdue.Add((
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetGuid(2),
                    reader.IsDBNull(3) ? null : reader.GetGuid(3),
                    reader.GetDateTime(4)));
            }
        }

        foreach (var ticket in overdue)
        {
            await OutboxWriter.EnqueueAsync(connection, transaction, Guid.NewGuid(), eventId => new TicketOverdue(
                eventId,
                ticket.Id,
                ticket.AuthorId,
                ticket.AssigneeId,
                ticket.Title,
                DateTime.SpecifyKind(ticket.DueAt, DateTimeKind.Utc),
                DateTimeOffset.UtcNow), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        SupportMetrics.TicketsOverdue.Inc(overdue.Count);
        return overdue.Count;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} tickets passed their deadline")]
    private static partial void LogOverdue(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "The deadline check failed")]
    private static partial void LogCheckFailed(ILogger logger, Exception exception);
}
