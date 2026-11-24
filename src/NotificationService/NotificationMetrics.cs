using Prometheus;

namespace NotificationService;

internal static class NotificationMetrics
{
    public static readonly Counter Processed = Metrics.CreateCounter(
        "intranova_notification_events_processed_total", "Ticket events turned into notifications.", "type");

    public static readonly Counter Duplicates = Metrics.CreateCounter(
        "intranova_notification_events_duplicate_total", "Redelivered ticket events ignored by the idempotent consumer.", "type");
}
