using System.Diagnostics;
using Serilog.Context;

namespace IntraNova.Common.Observability;

/// <summary>
/// Correlation id of the current business operation. It comes from the X-Correlation-Id header
/// (or is created at the edge), is written to every log line as CorrelationId, is stored with
/// outbox events and travels in the MassTransit CorrelationId header to workers and SignalR pushes.
/// </summary>
public static class CorrelationContext
{
    public const string HeaderName = "X-Correlation-Id";
    public const string LogProperty = "CorrelationId";
    public const string TagName = "correlation.id";

    private static readonly AsyncLocal<Guid?> CurrentValue = new();

    public static Guid? Current => CurrentValue.Value;

    /// <summary>Accepts a non-empty GUID from a client; anything else starts a new correlation.</summary>
    public static Guid ParseOrCreate(string? value) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty ? id : Guid.NewGuid();

    /// <summary>Makes <paramref name="id"/> current for logs, traces and published messages until disposed.</summary>
    public static IDisposable Begin(Guid id)
    {
        var previous = CurrentValue.Value;
        CurrentValue.Value = id;
        Activity.Current?.SetTag(TagName, id.ToString());
        return new Scope(previous, LogContext.PushProperty(LogProperty, id));
    }

    private sealed class Scope(Guid? previous, IDisposable logScope) : IDisposable
    {
        public void Dispose()
        {
            logScope.Dispose();
            CurrentValue.Value = previous;
        }
    }
}
