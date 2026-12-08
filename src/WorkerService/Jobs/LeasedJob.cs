using System.Diagnostics;
using IntraNova.Common.Observability;

namespace WorkerService.Jobs;

/// <summary>
/// A periodic job that runs on at most one replica at a time. Each replica polls every few seconds;
/// the replica that acquires the lease in intranova_worker.jobs runs the job, records the outcome and
/// schedules the next run. Durations and results go to Prometheus.
/// </summary>
public abstract partial class LeasedJob(JobLeaseStore leases, ILogger logger) : BackgroundService
{
    private static readonly TimeSpan MaxPollInterval = TimeSpan.FromSeconds(5);

    private readonly string _owner = $"{Environment.MachineName}/{Guid.NewGuid():N}";

    public abstract string Name { get; }

    protected abstract TimeSpan Interval { get; }

    /// <summary>A run must finish well within the lease, otherwise another replica may start the job again.</summary>
    protected virtual TimeSpan Lease => TimeSpan.FromMinutes(2);

    protected virtual bool Enabled => true;

    /// <summary>Does the work and returns how many items were processed.</summary>
    protected abstract Task<int> RunOnceAsync(CancellationToken cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var poll = Interval < MaxPollInterval ? Interval : MaxPollInterval;
        var registered = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (Enabled)
                {
                    if (!registered)
                    {
                        await leases.EnsureAsync(Name, stoppingToken);
                        registered = true;
                    }

                    await TryRunAsync(stoppingToken);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                LogLeaseError(logger, exception, Name);
            }

            try
            {
                await Task.Delay(poll, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    internal async Task<bool> TryRunAsync(CancellationToken cancellationToken)
    {
        var attempts = await leases.TryAcquireAsync(Name, _owner, Lease, cancellationToken);
        if (attempts is null)
        {
            WorkerMetrics.JobLeaseSkipped.WithLabels(Name).Inc();
            return false;
        }

        using var activity = ObservabilityExtensions.ActivitySource.StartActivity($"job {Name}");
        activity?.SetTag("job.name", Name);
        using var correlation = CorrelationContext.Begin(Guid.NewGuid());
        var started = Stopwatch.GetTimestamp();
        try
        {
            var processed = await RunOnceAsync(cancellationToken);
            var duration = Stopwatch.GetElapsedTime(started);
            if (!await leases.CompleteAsync(Name, _owner, duration, processed, Interval, cancellationToken))
            {
                LogLeaseLost(logger, Name);
            }

            WorkerMetrics.JobDuration.WithLabels(Name, "success").Observe(duration.TotalSeconds);
            WorkerMetrics.JobRuns.WithLabels(Name, "success").Inc();
            activity?.SetTag("job.processed", processed);
            return true;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            var duration = Stopwatch.GetElapsedTime(started);
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            await leases.FailAsync(Name, _owner, duration, $"{exception.GetType().Name}: {exception.Message}",
                JobSchedule.RetryDelay(attempts.Value + 1, Interval), cancellationToken);
            WorkerMetrics.JobDuration.WithLabels(Name, "error").Observe(duration.TotalSeconds);
            WorkerMetrics.JobRuns.WithLabels(Name, "error").Inc();
            LogJobFailed(logger, exception, Name, attempts.Value + 1);
            return true;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {Job} failed (consecutive failures: {Attempts}); it will be retried with backoff")]
    private static partial void LogJobFailed(ILogger logger, Exception exception, string job, int attempts);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The lease on job {Job} expired before the run finished")]
    private static partial void LogLeaseLost(ILogger logger, string job);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not check the lease of job {Job}")]
    private static partial void LogLeaseError(ILogger logger, Exception exception, string job);
}
