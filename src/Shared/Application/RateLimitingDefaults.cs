using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntraNova.Common.Application;

/// <summary>
/// Fixed-window request limits. Every request counts against its user (or its client IP when anonymous);
/// sign-in and registration additionally use the stricter "auth" policy per client IP.
/// </summary>
public static class RateLimitingDefaults
{
    public const string AuthPolicy = "auth";

    internal static void AddIntraNovaRateLimiting(this WebApplicationBuilder builder)
    {
        var permitsPerMinute = Math.Max(1, builder.Configuration.GetValue("RateLimiting:PermitsPerMinute", 600));
        var authPermitsPerMinute = Math.Max(1, builder.Configuration.GetValue("RateLimiting:AuthPermitsPerMinute", 20));

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                var problems = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                await problems.WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context.HttpContext,
                    ProblemDetails =
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Type = "urn:intranova:rate-limited",
                        Title = "Too many requests. Try again later."
                    }
                });
            };

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                WebApplicationDefaults.IsInfrastructurePath(context.Request.Path)
                    ? RateLimitPartition.GetNoLimiter("infrastructure")
                    : RateLimitPartition.GetFixedWindowLimiter(
                        PartitionKey(context.User, context.Connection.RemoteIpAddress),
                        _ => Window(permitsPerMinute)));

            options.AddPolicy(AuthPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                "auth:" + ClientAddress(context.Connection.RemoteIpAddress),
                _ => Window(authPermitsPerMinute)));
        });
    }

    /// <summary>Authenticated requests are limited per user, anonymous ones per client address.</summary>
    internal static string PartitionKey(ClaimsPrincipal? user, IPAddress? address)
    {
        var subject = user?.Identity?.IsAuthenticated == true ? user.FindFirst("sub")?.Value : null;
        return string.IsNullOrEmpty(subject) ? "ip:" + ClientAddress(address) : "user:" + subject;
    }

    private static string ClientAddress(IPAddress? address) => address?.ToString() ?? "unknown";

    private static FixedWindowRateLimiterOptions Window(int permits) => new()
    {
        PermitLimit = permits,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
        AutoReplenishment = true
    };
}
