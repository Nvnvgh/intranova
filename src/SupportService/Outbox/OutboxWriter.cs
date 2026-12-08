using System.Diagnostics;
using System.Text.Json;
using IntraNova.Common.Observability;
using IntraNova.Messaging;
using Npgsql;
using NpgsqlTypes;

namespace SupportService.Outbox;

/// <summary>
/// Transactional outbox: an event is stored in the same transaction as the ticket change,
/// so a change is never lost or published without being committed.
/// </summary>
internal static class OutboxWriter
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly Dictionary<string, Type> MessageTypes = new(StringComparer.Ordinal)
    {
        [nameof(TicketCreated)] = typeof(TicketCreated),
        [nameof(TicketStatusChanged)] = typeof(TicketStatusChanged),
        [nameof(TicketOverdue)] = typeof(TicketOverdue),
    };

    internal static async Task EnqueueAsync<T>(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid eventId,
        Func<Guid, T> createMessage,
        CancellationToken cancellationToken) where T : class
    {
        if (!MessageTypes.ContainsKey(typeof(T).Name))
        {
            throw new InvalidOperationException($"Register {typeof(T).Name} as an outbox message type.");
        }

        await using var command = new NpgsqlCommand("""
            INSERT INTO intranova_support.outbox_messages (id, message_type, payload, correlation_id, trace_parent)
            VALUES (@id, @message_type, @payload, @correlation_id, @trace_parent)
            """, connection, transaction);
        command.Parameters.AddWithValue("id", eventId);
        command.Parameters.AddWithValue("message_type", typeof(T).Name);
        command.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(createMessage(eventId), JsonOptions));
        // Saved so the publisher can continue the same trace and correlation after the HTTP request has ended.
        command.Parameters.AddWithValue("correlation_id", NpgsqlDbType.Uuid, (object?)CorrelationContext.Current ?? DBNull.Value);
        command.Parameters.AddWithValue("trace_parent", NpgsqlDbType.Varchar, (object?)Activity.Current?.Id ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    internal static Type? ResolveType(string messageType) => MessageTypes.GetValueOrDefault(messageType);
}

/// <summary>
/// Exponential backoff for failed outbox deliveries: 2, 4, 8 … seconds, capped at five minutes.
/// After <see cref="MaxAttempts"/> failures the message is a poison message and becomes Dead.
/// </summary>
public static class OutboxRetryPolicy
{
    public const int MaxAttempts = 10;
    public static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(5);

    public static string StatusAfterFailure(int failedAttempts) =>
        failedAttempts >= MaxAttempts ? OutboxStatuses.Dead : OutboxStatuses.Pending;

    public static TimeSpan DelayAfter(int failedAttempts)
    {
        if (failedAttempts < 1)
        {
            return TimeSpan.Zero;
        }

        var seconds = Math.Pow(2, Math.Min(failedAttempts, 20));
        return TimeSpan.FromSeconds(Math.Min(seconds, MaxDelay.TotalSeconds));
    }
}

public static class OutboxStatuses
{
    public const string Pending = "Pending";
    public const string Processing = "Processing";
    public const string Published = "Published";
    public const string Dead = "Dead";
}
