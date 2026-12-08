using System.Diagnostics;
using System.Text.Json;
using IntraNova.Common.Observability;
using MassTransit;
using Npgsql;
using NpgsqlTypes;

namespace SupportService.Outbox;

/// <summary>
/// Delivers outbox events to RabbitMQ using leases, so several replicas can run it safely:
/// <list type="number">
/// <item>Claim: a short transaction marks a batch as Processing, owned by this instance until the lease expires.</item>
/// <item>Publish outside any transaction, continuing the trace and correlation of the original HTTP request.</item>
/// <item>Complete as Published, or return to Pending with backoff; after <see cref="OutboxRetryPolicy.MaxAttempts"/> failures the message is Dead.</item>
/// </list>
/// A crashed instance's lease simply expires and another instance reclaims the message.
/// The outbox id is the MassTransit MessageId and the event's EventId, so consumers drop duplicates.
/// </summary>
internal sealed partial class OutboxPublisher(
    NpgsqlDataSource dataSource,
    IBus bus,
    ILogger<OutboxPublisher> logger) : BackgroundService
{
    private const int BatchSize = 20;
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);

    private readonly string _instanceId = InstanceId();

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
        var started = Stopwatch.GetTimestamp();
        var claimed = await ClaimAsync(cancellationToken);
        foreach (var message in claimed)
        {
            await PublishAsync(message, cancellationToken);
        }

        if (claimed.Count > 0)
        {
            SupportMetrics.OutboxBatchDuration.Observe(Stopwatch.GetElapsedTime(started).TotalSeconds);
        }

        return claimed.Count;
    }

    private async Task<List<ClaimedMessage>> ClaimAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            WITH candidates AS (
                SELECT id
                FROM intranova_support.outbox_messages
                WHERE (status = 'Pending' AND next_attempt_at <= statement_timestamp())
                   OR (status = 'Processing' AND locked_until < statement_timestamp())
                ORDER BY occurred_at
                LIMIT @limit
                FOR UPDATE SKIP LOCKED
            )
            UPDATE intranova_support.outbox_messages AS m
            SET status = 'Processing',
                locked_by = @owner,
                locked_until = statement_timestamp() + @lease,
                updated_at = statement_timestamp()
            FROM candidates
            WHERE m.id = candidates.id
            RETURNING m.id, m.message_type, m.payload::text, m.attempts, m.correlation_id, m.trace_parent
            """);
        command.Parameters.AddWithValue("limit", BatchSize);
        command.Parameters.AddWithValue("owner", _instanceId);
        command.Parameters.AddWithValue("lease", LeaseDuration);

        var claimed = new List<ClaimedMessage>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            claimed.Add(new ClaimedMessage(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.IsDBNull(4) ? null : reader.GetGuid(4),
                reader.IsDBNull(5) ? null : reader.GetString(5)));
        }

        return claimed;
    }

    private async Task PublishAsync(ClaimedMessage message, CancellationToken cancellationToken)
    {
        // Continue the trace of the HTTP request that wrote the event: WebAPI → RabbitMQ → Worker → DB.
        ActivityContext.TryParse(message.TraceParent, null, out var parent);
        using var activity = ObservabilityExtensions.ActivitySource.StartActivity("outbox publish", ActivityKind.Producer, parent);
        activity?.SetTag("messaging.message.id", message.Id);
        activity?.SetTag("messaging.message.type", message.Type);
        using var correlation = CorrelationContext.Begin(message.CorrelationId ?? message.Id);

        try
        {
            var type = OutboxWriter.ResolveType(message.Type)
                ?? throw new InvalidOperationException($"Unknown outbox message type {message.Type}.");
            var payload = JsonSerializer.Deserialize(message.Payload, type, OutboxWriter.JsonOptions)
                ?? throw new InvalidOperationException("The outbox payload is empty.");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(PublishTimeout);
            await bus.Publish(payload, type, Pipe.Execute<PublishContext>(context =>
            {
                context.MessageId = message.Id;
                context.CorrelationId = message.CorrelationId ?? message.Id;
            }), timeout.Token);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            await RecordFailureAsync(message, exception, cancellationToken);
            return;
        }

        // The event is in RabbitMQ. A database error here is not a delivery failure: the message keeps
        // its lease, is re-claimed after it expires and published again; consumers drop the duplicate.
        SupportMetrics.OutboxPublished.WithLabels(message.Type).Inc();
        try
        {
            if (!await CompleteAsync(message.Id, cancellationToken))
            {
                LogLeaseLost(logger, message.Id);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogCompleteFailed(logger, exception, message.Id);
        }
    }

    private async Task RecordFailureAsync(ClaimedMessage message, Exception exception, CancellationToken cancellationToken)
    {
        var attempts = message.Attempts + 1;
        var status = OutboxRetryPolicy.StatusAfterFailure(attempts);
        try
        {
            await FailAsync(message.Id, attempts, status, exception, cancellationToken);
        }
        catch (Exception databaseError) when (!cancellationToken.IsCancellationRequested)
        {
            // The lease expires and the message is retried; keep processing the rest of the batch.
            LogCompleteFailed(logger, databaseError, message.Id);
        }

        SupportMetrics.OutboxFailures.WithLabels(message.Type).Inc();
        if (status == OutboxStatuses.Dead)
        {
            SupportMetrics.OutboxDead.WithLabels(message.Type).Inc();
            LogDead(logger, exception, message.Id, message.Type, attempts);
        }
        else
        {
            LogPublishFailed(logger, exception, message.Id, message.Type, attempts);
        }
    }

    /// <summary>Completes only while this instance still owns the lease.</summary>
    private async Task<bool> CompleteAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE intranova_support.outbox_messages
            SET status = 'Published', published_at = statement_timestamp(), attempts = attempts + 1,
                locked_by = NULL, locked_until = NULL, last_error = NULL, updated_at = statement_timestamp()
            WHERE id = @id AND locked_by = @owner
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("owner", _instanceId);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private async Task FailAsync(Guid id, int attempts, string status, Exception exception, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE intranova_support.outbox_messages
            SET status = @status, attempts = @attempts, next_attempt_at = statement_timestamp() + @delay,
                last_error = @error, locked_by = NULL, locked_until = NULL, updated_at = statement_timestamp()
            WHERE id = @id AND locked_by = @owner
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("owner", _instanceId);
        command.Parameters.AddWithValue("status", status);
        command.Parameters.AddWithValue("attempts", attempts);
        command.Parameters.AddWithValue("delay", OutboxRetryPolicy.DelayAfter(attempts));
        command.Parameters.AddWithValue("error", NpgsqlDbType.Varchar, Truncate($"{exception.GetType().Name}: {exception.Message}", 500));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string InstanceId()
    {
        var id = $"{Environment.MachineName}/{Guid.NewGuid():N}";
        return id.Length <= 100 ? id : id[^100..];
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    private sealed record ClaimedMessage(Guid Id, string Type, string Payload, int Attempts, Guid? CorrelationId, string? TraceParent);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox message {MessageId} ({MessageType}) failed on attempt {Attempt}; it will be retried")]
    private static partial void LogPublishFailed(ILogger logger, Exception exception, Guid messageId, string messageType, int attempt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox message {MessageId} ({MessageType}) failed {Attempt} times and is now Dead")]
    private static partial void LogDead(ILogger logger, Exception exception, Guid messageId, string messageType, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The lease on outbox message {MessageId} expired before it was completed; another instance may publish it again")]
    private static partial void LogLeaseLost(ILogger logger, Guid messageId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not record the state of outbox message {MessageId}; it is retried after its lease expires")]
    private static partial void LogCompleteFailed(ILogger logger, Exception exception, Guid messageId);

    [LoggerMessage(Level = LogLevel.Error, Message = "The outbox batch could not be processed")]
    private static partial void LogBatchFailed(ILogger logger, Exception exception);
}
