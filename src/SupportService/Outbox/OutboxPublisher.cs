using System.Text.Json;
using IntraNova.Common.Observability;
using MassTransit;
using Npgsql;

namespace SupportService.Outbox;

/// <summary>
/// Background worker that delivers stored events to RabbitMQ. Several replicas can run it at once:
/// FOR UPDATE SKIP LOCKED hands each message to one worker, and failed deliveries are retried with backoff.
/// The outbox id becomes the MassTransit MessageId and the event's EventId, so consumers can drop duplicates.
/// </summary>
internal sealed partial class OutboxPublisher(
    NpgsqlDataSource dataSource,
    IBus bus,
    ILogger<OutboxPublisher> logger) : BackgroundService
{
    private const int BatchSize = 20;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var processed = 0;
            try
            {
                processed = await PublishBatchAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                LogBatchFailed(logger, exception);
            }

            if (processed < BatchSize)
            {
                try
                {
                    await Task.Delay(PollInterval, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    internal async Task<int> PublishBatchAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var pending = new List<(Guid Id, string Type, string Payload, int Attempts)>();
        await using (var select = new NpgsqlCommand("""
            SELECT id, message_type, payload::text, attempts
            FROM intranova_support.outbox_messages
            WHERE published_at IS NULL AND next_attempt_at <= statement_timestamp()
            ORDER BY occurred_at
            LIMIT @limit
            FOR UPDATE SKIP LOCKED
            """, connection, transaction))
        {
            select.Parameters.AddWithValue("limit", BatchSize);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                pending.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3)));
            }
        }

        foreach (var message in pending)
        {
            using var activity = ObservabilityExtensions.ActivitySource.StartActivity("outbox publish");
            activity?.SetTag("messaging.message.id", message.Id);
            activity?.SetTag("messaging.message.type", message.Type);
            try
            {
                var type = OutboxWriter.ResolveType(message.Type)
                    ?? throw new InvalidOperationException($"Unknown outbox message type {message.Type}.");
                var payload = JsonSerializer.Deserialize(message.Payload, type, OutboxWriter.JsonOptions)
                    ?? throw new InvalidOperationException("The outbox payload is empty.");

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(PublishTimeout);
                await bus.Publish(payload, type, Pipe.Execute<PublishContext>(context => context.MessageId = message.Id), timeout.Token);

                await using var markPublished = new NpgsqlCommand(
                    "UPDATE intranova_support.outbox_messages SET published_at = statement_timestamp(), attempts = attempts + 1 WHERE id = @id",
                    connection,
                    transaction);
                markPublished.Parameters.AddWithValue("id", message.Id);
                await markPublished.ExecuteNonQueryAsync(cancellationToken);
                SupportMetrics.OutboxPublished.WithLabels(message.Type).Inc();
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                var attempts = message.Attempts + 1;
                await using var markFailed = new NpgsqlCommand("""
                    UPDATE intranova_support.outbox_messages
                    SET attempts = @attempts, next_attempt_at = statement_timestamp() + @delay, last_error = @error
                    WHERE id = @id
                    """, connection, transaction);
                markFailed.Parameters.AddWithValue("id", message.Id);
                markFailed.Parameters.AddWithValue("attempts", attempts);
                markFailed.Parameters.AddWithValue("delay", OutboxRetryPolicy.DelayAfter(attempts));
                markFailed.Parameters.AddWithValue("error", Truncate($"{exception.GetType().Name}: {exception.Message}", 500));
                await markFailed.ExecuteNonQueryAsync(cancellationToken);
                SupportMetrics.OutboxFailures.WithLabels(message.Type).Inc();
                LogPublishFailed(logger, exception, message.Id, message.Type, attempts);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return pending.Count;
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox message {MessageId} ({MessageType}) failed on attempt {Attempt}; it will be retried")]
    private static partial void LogPublishFailed(ILogger logger, Exception exception, Guid messageId, string messageType, int attempt);

    [LoggerMessage(Level = LogLevel.Error, Message = "The outbox batch could not be processed")]
    private static partial void LogBatchFailed(ILogger logger, Exception exception);
}
