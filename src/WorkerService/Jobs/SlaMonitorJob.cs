using System.Security.Cryptography;
using IntraNova.Common.Application;
using IntraNova.Messaging;
using MassTransit;
using Microsoft.Extensions.Options;
using Npgsql;

namespace WorkerService.Jobs;

/// <summary>
/// Deadline control: marks open tickets past their deadline and publishes TicketOverdue for them.
/// Tickets are marked in a short transaction and published afterwards, so ticket rows are not locked
/// during broker calls. If publishing fails the unpublished tickets are released and retried; the event id
/// is derived from the ticket and its deadline, so a repeated publish is dropped by the consumer.
/// </summary>
public sealed partial class SlaMonitorJob(
    NpgsqlDataSource dataSource,
    IBus bus,
    IConfiguration configuration,
    IOptions<FeatureFlags> features,
    JobLeaseStore leases,
    ILogger<SlaMonitorJob> logger) : LeasedJob(leases, logger)
{
    private const int BatchSize = 100;
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);

    public override string Name => "sla-monitor";

    protected override TimeSpan Interval =>
        TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Worker:SlaCheckIntervalSeconds", 30), 1, 3600));

    protected override bool Enabled => features.Value.SlaMonitor;

    protected override async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        // 1. Claim: mark the tickets in a short transaction, so ticket rows are never locked while
        //    talking to RabbitMQ and SupportService requests on them are not blocked.
        var overdue = new List<(Guid Id, string Title, Guid AuthorId, Guid? AssigneeId, DateTime DueAt)>();
        await using (var claim = dataSource.CreateCommand("""
            UPDATE intranova_support.tickets AS t
            SET overdue_notified_at = statement_timestamp()
            FROM (
                SELECT id FROM intranova_support.tickets
                WHERE status IN ('New', 'InProgress')
                  AND due_at < statement_timestamp()
                  AND overdue_notified_at IS NULL
                ORDER BY due_at
                LIMIT @limit
                FOR UPDATE SKIP LOCKED
            ) AS due
            WHERE t.id = due.id
            RETURNING t.id, t.title, t.author_id, t.assignee_id, t.due_at
            """))
        {
            claim.Parameters.AddWithValue("limit", BatchSize);
            await using var reader = await claim.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                overdue.Add((reader.GetGuid(0), reader.GetString(1), reader.GetGuid(2),
                    reader.IsDBNull(3) ? null : reader.GetGuid(3), reader.GetDateTime(4)));
            }
        }

        // 2. Publish outside the transaction with a timeout. On failure the unpublished tickets are
        //    released so the next run retries them; the stable event id lets the consumer drop a duplicate.
        var published = 0;
        try
        {
            foreach (var ticket in overdue)
            {
                var dueAt = DateTime.SpecifyKind(ticket.DueAt, DateTimeKind.Utc);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(PublishTimeout);
                await bus.Publish(new TicketOverdue(
                    OverdueEventId.For(ticket.Id, dueAt),
                    ticket.Id,
                    ticket.AuthorId,
                    ticket.AssigneeId,
                    ticket.Title,
                    dueAt,
                    DateTimeOffset.UtcNow), timeout.Token);
                published++;
            }
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            await ReleaseAsync(overdue.Skip(published).Select(ticket => ticket.Id).ToArray());
            throw;
        }

        if (overdue.Count > 0)
        {
            WorkerMetrics.TicketsOverdue.Inc(overdue.Count);
            LogOverdue(logger, overdue.Count);
        }

        return overdue.Count;
    }

    private async Task ReleaseAsync(Guid[] ticketIds)
    {
        if (ticketIds.Length == 0)
        {
            return;
        }

        try
        {
            await using var release = dataSource.CreateCommand(
                "UPDATE intranova_support.tickets SET overdue_notified_at = NULL WHERE id = ANY(@ids)");
            release.Parameters.AddWithValue("ids", ticketIds);
            await release.ExecuteNonQueryAsync(CancellationToken.None);
        }
        catch (NpgsqlException exception)
        {
            LogReleaseFailed(logger, exception, ticketIds.Length);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not release {Count} overdue tickets after a failed publish; they will not be reported again")]
    private static partial void LogReleaseFailed(ILogger logger, Exception exception, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} tickets passed their deadline")]
    private static partial void LogOverdue(ILogger logger, int count);
}

/// <summary>A stable event id per ticket deadline: the same overdue ticket always yields the same id.</summary>
public static class OverdueEventId
{
    public static Guid For(Guid ticketId, DateTime dueAtUtc)
    {
        Span<byte> input = stackalloc byte[24];
        ticketId.TryWriteBytes(input);
        BitConverter.TryWriteBytes(input[16..], DateTime.SpecifyKind(dueAtUtc, DateTimeKind.Utc).Ticks);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(input, hash);
        var bytes = hash[..16].ToArray();
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x50); // version 5 style, name-based
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // RFC 4122 variant
        return new Guid(bytes);
    }
}
