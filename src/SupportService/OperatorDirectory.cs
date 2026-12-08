using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace SupportService;

public sealed record OperatorInfo(Guid Id, string Username);

public enum OperatorLookupStatus
{
    Found,
    NotFound,
    NotOperator,
    Unavailable
}

public readonly record struct OperatorLookup(OperatorLookupStatus Status, OperatorInfo? Operator = null);

public interface IOperatorDirectory
{
    Task<OperatorLookup> FindOperatorAsync(Guid userId, string accessToken, CancellationToken cancellationToken);
}

/// <summary>
/// Checks with IdentityService that the chosen assignee exists and is an operator.
/// The caller's own token is forwarded, so IdentityService applies its own access rules.
/// </summary>
internal sealed partial class HttpOperatorDirectory(HttpClient client, ILogger<HttpOperatorDirectory> logger) : IOperatorDirectory
{
    public async Task<OperatorLookup> FindOperatorAsync(Guid userId, string accessToken, CancellationToken cancellationToken)
    {
        if (client.BaseAddress is null)
        {
            return new OperatorLookup(OperatorLookupStatus.Unavailable);
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"api/users/{userId:D}", UriKind.Relative));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new OperatorLookup(OperatorLookupStatus.NotFound);
            }

            if (!response.IsSuccessStatusCode)
            {
                LogUnexpectedStatus(logger, (int)response.StatusCode);
                return new OperatorLookup(OperatorLookupStatus.Unavailable);
            }

            var user = await response.Content.ReadFromJsonAsync<IdentityUser>(cancellationToken);
            if (user is null)
            {
                return new OperatorLookup(OperatorLookupStatus.Unavailable);
            }

            return user.Role == "Operator"
                ? new OperatorLookup(OperatorLookupStatus.Found, new OperatorInfo(user.Id, user.Username))
                : new OperatorLookup(OperatorLookupStatus.NotOperator);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            LogUnavailable(logger, exception);
            return new OperatorLookup(OperatorLookupStatus.Unavailable);
        }
    }

    private sealed record IdentityUser(Guid Id, string Username, string Role);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IdentityService answered the operator lookup with HTTP {StatusCode}")]
    private static partial void LogUnexpectedStatus(ILogger logger, int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IdentityService is unavailable for the operator lookup")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);
}
