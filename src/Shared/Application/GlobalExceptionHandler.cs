using System.Data.Common;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace IntraNova.Common.Application;

/// <summary>
/// Turns unhandled exceptions into RFC 7807 responses without leaking exception details.
/// </summary>
internal sealed partial class GlobalExceptionHandler(
    IProblemDetailsService problemDetails,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, type, title) = Classify(exception, httpContext.RequestAborted.IsCancellationRequested);
        if (status >= StatusCodes.Status500InternalServerError)
        {
            LogUnhandled(logger, exception, httpContext.Request.Method, httpContext.Request.Path);
        }

        httpContext.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails =
            {
                Status = status,
                Type = type,
                Title = title
            }
        });
    }

    internal static (int Status, string Type, string Title) Classify(Exception exception, bool requestAborted) => exception switch
    {
        BadHttpRequestException badRequest => (badRequest.StatusCode, "urn:intranova:bad-request", "The request is invalid"),
        OperationCanceledException when requestAborted => (499, "urn:intranova:request-aborted", "The client closed the request"),
        DbException or TimeoutException => (StatusCodes.Status503ServiceUnavailable, "urn:intranova:dependency-unavailable",
            "A required dependency is temporarily unavailable"),
        _ => (StatusCodes.Status500InternalServerError, "urn:intranova:internal-error", "An unexpected error occurred")
    };

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception while processing {Method} {Path}")]
    private static partial void LogUnhandled(ILogger logger, Exception exception, string method, string path);
}
