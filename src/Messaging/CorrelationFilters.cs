using System.Diagnostics;
using IntraNova.Common.Observability;
using MassTransit;
using Prometheus;

namespace IntraNova.Messaging;

/// <summary>
/// Restores the correlation id from the message header for logs and outgoing messages,
/// and measures how long each message takes to process.
/// </summary>
public sealed class CorrelationConsumeFilter<T> : IFilter<ConsumeContext<T>> where T : class
{
    private static readonly Histogram Duration = Metrics.CreateHistogram(
        "intranova_message_processing_duration_seconds",
        "Time spent processing one RabbitMQ message, including retries inside the attempt.",
        new HistogramConfiguration
        {
            LabelNames = ["message_type", "result"],
            Buckets = Histogram.ExponentialBuckets(0.001, 2, 14)
        });

    public async Task Send(ConsumeContext<T> context, IPipe<ConsumeContext<T>> next)
    {
        var correlationId = context.CorrelationId ?? context.ConversationId ?? Guid.NewGuid();
        var started = Stopwatch.GetTimestamp();
        var result = "success";
        using (CorrelationContext.Begin(correlationId))
        {
            try
            {
                await next.Send(context);
            }
            catch
            {
                result = "error";
                throw;
            }
            finally
            {
                Duration.WithLabels(typeof(T).Name, result).Observe(Stopwatch.GetElapsedTime(started).TotalSeconds);
            }
        }
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("correlation");
}

/// <summary>
/// Messages published while handling a request or a message keep its correlation id. It overrides
/// MassTransit's convention of copying EventId into CorrelationId, which would break the chain.
/// </summary>
public sealed class CorrelationPublishFilter<T> : IFilter<PublishContext<T>> where T : class
{
    public Task Send(PublishContext<T> context, IPipe<PublishContext<T>> next)
    {
        if (CorrelationContext.Current is { } correlationId)
        {
            context.CorrelationId = correlationId;
        }

        return next.Send(context);
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("correlation");
}
