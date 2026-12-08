using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace IntraNova.Common.Observability;

public static class ObservabilityExtensions
{
    /// <summary>Activity source for custom spans (outbox, background workers).</summary>
    public static readonly ActivitySource ActivitySource = new("IntraNova");

    /// <summary>
    /// JSON logs to stdout (collected by Filebeat into Elasticsearch), OpenTelemetry traces
    /// exported over OTLP to Jaeger when OTEL_EXPORTER_OTLP_ENDPOINT is set.
    /// </summary>
    public static void AddIntraNovaObservability(this WebApplicationBuilder builder)
    {
        var serviceName = builder.Configuration["OTEL_SERVICE_NAME"] ?? builder.Environment.ApplicationName;

        builder.Host.UseSerilog((context, logger) => logger
                .ReadFrom.Configuration(context.Configuration)
                .MinimumLevel.Information()
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
                .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("service", serviceName)
                .Enrich.WithProperty("environment", context.HostingEnvironment.EnvironmentName)
                .WriteTo.Console(new RenderedCompactJsonFormatter()),
            preserveStaticLogger: true);

        var otlpEndpoint = builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing =>
            {
                tracing
                    .SetSampler(new SkipOrphanClientSpansSampler())
                    .AddSource(ActivitySource.Name, "MassTransit", "Npgsql")
                    .AddAspNetCoreInstrumentation(options =>
                        options.Filter = context => !Application.WebApplicationDefaults.IsInfrastructurePath(context.Request.Path))
                    .AddHttpClientInstrumentation();
                if (!string.IsNullOrWhiteSpace(otlpEndpoint))
                {
                    tracing.AddOtlpExporter(options => options.Endpoint = new Uri(otlpEndpoint));
                }
            });
    }
}

/// <summary>
/// Drops database and HTTP client spans that have no parent: background polls (outbox claims, lease checks,
/// health probes) would otherwise create thousands of one-span traces. Client calls made while handling a
/// request, a message or a job keep their parent and are recorded.
/// </summary>
internal sealed class SkipOrphanClientSpansSampler : Sampler
{
    private static readonly SamplingResult Drop = new(SamplingDecision.Drop);
    private static readonly SamplingResult Record = new(SamplingDecision.RecordAndSample);

    public override SamplingResult ShouldSample(in SamplingParameters samplingParameters) =>
        samplingParameters.ParentContext.TraceId == default && samplingParameters.Kind == ActivityKind.Client
            ? Drop
            : Record;
}
