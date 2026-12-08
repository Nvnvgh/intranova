namespace IntraNova.Common.Application;

/// <summary>
/// Feature flags from configuration, e.g. the environment variable Features__RateLimiting=false.
/// In Kubernetes they live in the intranova-config ConfigMap.
/// </summary>
public sealed class FeatureFlags
{
    public const string SectionName = "Features";

    /// <summary>Per-user and per-IP request limits (HTTP 429 when exceeded).</summary>
    public bool RateLimiting { get; set; } = true;

    /// <summary>NotificationService pushes notifications to browsers over SignalR.</summary>
    public bool RealtimeNotifications { get; set; } = true;

    /// <summary>WorkerService runs the periodic deadline (SLA) check.</summary>
    public bool SlaMonitor { get; set; } = true;
}
