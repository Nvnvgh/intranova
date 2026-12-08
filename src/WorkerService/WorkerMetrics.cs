using Prometheus;

namespace WorkerService;

internal static class WorkerMetrics
{
    public static readonly Counter Processed = Metrics.CreateCounter(
        "intranova_notification_events_processed_total", "Ticket events turned into notifications.", "type");

    public static readonly Counter Duplicates = Metrics.CreateCounter(
        "intranova_notification_events_duplicate_total", "Redelivered ticket events ignored by the idempotent consumer.", "type");

    public static readonly Counter TicketsOverdue = Metrics.CreateCounter(
        "intranova_tickets_overdue_total", "Open tickets detected past their deadline.");

    public static readonly Histogram JobDuration = Metrics.CreateHistogram(
        "intranova_job_duration_seconds", "Duration of one run of a periodic background job.",
        new HistogramConfiguration
        {
            LabelNames = ["task", "result"],
            Buckets = Histogram.ExponentialBuckets(0.001, 2, 16)
        });

    public static readonly Counter JobRuns = Metrics.CreateCounter(
        "intranova_job_runs_total", "Runs of periodic background jobs.", "task", "result");

    public static readonly Counter JobLeaseSkipped = Metrics.CreateCounter(
        "intranova_job_lease_skipped_total", "Job runs skipped because another instance holds the lease or the job is not due.", "task");

    public static readonly Gauge TasksPending = Metrics.CreateGauge(
        "intranova_tasks_pending_total",
        "Work waiting to be done: outbox events not yet delivered, new tickets without an assignee, open overdue tickets.",
        "queue");

    public static readonly Gauge OutboxDead = Metrics.CreateGauge(
        "intranova_outbox_dead_messages", "Outbox events that exhausted their attempts (poison messages).");

    public static readonly Gauge OpenTickets = Metrics.CreateGauge(
        "intranova_tickets_open", "Tickets by status.", "status");
}
