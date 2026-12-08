using IntraNova.Common.Observability;
using Microsoft.AspNetCore.Http;

namespace IntraNova.Common.Application;

/// <summary>Reads or creates X-Correlation-Id and returns it in the response.</summary>
internal sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = CorrelationContext.ParseOrCreate(context.Request.Headers[CorrelationContext.HeaderName]);
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[CorrelationContext.HeaderName] = correlationId.ToString();
            return Task.CompletedTask;
        });

        using (CorrelationContext.Begin(correlationId))
        {
            await next(context);
        }
    }
}
