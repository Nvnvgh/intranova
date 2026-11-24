using System.Text.Json;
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
            INSERT INTO intranova_support.outbox_messages (id, message_type, payload)
            VALUES (@id, @message_type, @payload)
            """, connection, transaction);
        command.Parameters.AddWithValue("id", eventId);
        command.Parameters.AddWithValue("message_type", typeof(T).Name);
        command.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(createMessage(eventId), JsonOptions));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    internal static Type? ResolveType(string messageType) => MessageTypes.GetValueOrDefault(messageType);
}

/// <summary>Exponential backoff for failed outbox deliveries: 2, 4, 8 … seconds, capped at five minutes.</summary>
public static class OutboxRetryPolicy
{
    public static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(5);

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
