using Prometheus;

namespace SupportService;

/// <summary>Business metrics exposed on /metrics next to the HTTP and runtime metrics.</summary>
internal static class SupportMetrics
{
    public static readonly Counter TicketsCreated = Metrics.CreateCounter(
        "intranova_tickets_created_total", "Tickets created by employees.", "priority");

    public static readonly Counter TicketTransitions = Metrics.CreateCounter(
        "intranova_ticket_transitions_total", "Ticket workflow actions that changed a ticket.", "action");

    public static readonly Counter OutboxPublished = Metrics.CreateCounter(
        "intranova_outbox_published_total", "Outbox events delivered to RabbitMQ.", "type");

    public static readonly Counter OutboxFailures = Metrics.CreateCounter(
        "intranova_outbox_failures_total", "Failed outbox delivery attempts.", "type");

    public static readonly Counter OutboxDead = Metrics.CreateCounter(
        "intranova_outbox_dead_total", "Outbox events moved to Dead after the maximum number of attempts.", "type");

    public static readonly Histogram OutboxBatchDuration = Metrics.CreateHistogram(
        "intranova_outbox_batch_duration_seconds", "Time to claim and publish one outbox batch.",
        new HistogramConfiguration { Buckets = Histogram.ExponentialBuckets(0.001, 2, 14) });
}
