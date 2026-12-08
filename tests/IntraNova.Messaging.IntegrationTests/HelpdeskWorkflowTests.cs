using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using NUnit.Framework;
using IdentityProgram = IdentityService.Program;
using SupportProgram = SupportService.Program;

namespace IntraNova.Messaging.IntegrationTests;

public sealed class HelpdeskWorkflowTests
{
    private const string TicketsPath = "/api/tickets";
    private const string ProfilePath = "/api/users/me";
    private const string LoginPath = "/api/auth/login";

    [Test]
    public async Task EmployeeTicketSurvivesRestartAndOnlyWinningOperatorCanResolveIt()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var cancellationToken = timeout.Token;
        var settings = IntegrationTestHost.ReadSettings();
        var firstOperatorCredentials = Credentials.Create("operator-a");
        var secondOperatorCredentials = Credentials.Create("operator-b");
        var authorCredentials = Credentials.Create("employee");

        await using var identity = await StartIdentityAsync(settings, firstOperatorCredentials, cancellationToken);
        Assert.That(
            await SendForStatusAsync(identity.Client, HttpMethod.Get, ProfilePath, cancellationToken),
            Is.EqualTo(HttpStatusCode.Unauthorized));

        var author = await RegisterAndLoginEmployeeAsync(identity.Client, authorCredentials, cancellationToken);
        var otherEmployee = await RegisterAndLoginEmployeeAsync(
            identity.Client, Credentials.Create("employee"), cancellationToken);
        Assert.That(
            await SendForStatusAsync(identity.Client, HttpMethod.Post, LoginPath, cancellationToken,
                body: authorCredentials with { Password = "incorrect-test-password" }),
            Is.EqualTo(HttpStatusCode.Unauthorized));

        var firstOperator = await LoginAsync(identity.Client, firstOperatorCredentials, "Operator", cancellationToken);
        LoginPayload secondOperator;
        await using (var secondIdentity = await StartIdentityAsync(settings, secondOperatorCredentials, cancellationToken))
        {
            secondOperator = await LoginAsync(secondIdentity.Client, secondOperatorCredentials, "Operator", cancellationToken);
        }
        Assert.That(firstOperator.User.Id, Is.Not.EqualTo(secondOperator.User.Id));

        TicketPayload original;
        await using (var support = await StartSupportAsync(settings, cancellationToken))
        {
            original = await CheckTicketCreationAndAccessAsync(
                support.Client, author, otherEmployee, firstOperator, cancellationToken);
        }

        await using var restartedSupport = await StartSupportAsync(settings, cancellationToken);
        var persisted = await GetJsonAsync<TicketPayload>(
            restartedSupport.Client, TicketPath(original.Id), author.AccessToken, cancellationToken);
        Assert.That(persisted, Is.EqualTo(original));
        await CheckAssignmentRaceAndResolutionAsync(
            restartedSupport.Client, persisted, author, firstOperator, secondOperator, cancellationToken);
    }

    private static async Task<TicketPayload> CheckTicketCreationAndAccessAsync(
        HttpClient client,
        LoginPayload author,
        LoginPayload otherEmployee,
        LoginPayload firstOperator,
        CancellationToken cancellationToken)
    {
        var draft = new TicketDraft("Corporate email unavailable", "The employee cannot open the inbox.");
        Assert.That(await SendForStatusAsync(client, HttpMethod.Get, TicketsPath, cancellationToken),
            Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await SendForStatusAsync(client, HttpMethod.Post, TicketsPath, cancellationToken, body: draft),
            Is.EqualTo(HttpStatusCode.Unauthorized));

        var own = await CreateTicketAsync(client, author, draft, cancellationToken);
        var other = await CreateTicketAsync(client, otherEmployee,
            new TicketDraft("Printer unavailable", "The office printer is not responding."), cancellationToken);
        var ownList = await GetJsonAsync<TicketPayload[]>(client, TicketsPath, author.AccessToken, cancellationToken);
        var otherList = await GetJsonAsync<TicketPayload[]>(client, TicketsPath, otherEmployee.AccessToken, cancellationToken);
        Assert.That(ownList.Select(ticket => ticket.Id), Is.EqualTo(new[] { own.Id }));
        Assert.That(otherList.Select(ticket => ticket.Id), Is.EqualTo(new[] { other.Id }));
        Assert.That(await SendForStatusAsync(client, HttpMethod.Get, TicketPath(own.Id), cancellationToken,
                otherEmployee.AccessToken),
            Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await SendForStatusAsync(client, HttpMethod.Post, $"{TicketPath(own.Id)}/take", cancellationToken,
                author.AccessToken),
            Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await SendForStatusAsync(client, HttpMethod.Patch, $"{TicketPath(own.Id)}/status", cancellationToken,
                author.AccessToken, new TicketStatusUpdate("Resolved")),
            Is.EqualTo(HttpStatusCode.Forbidden));

        var operatorQueue = await GetJsonAsync<TicketPayload[]>(
            client, TicketsPath, firstOperator.AccessToken, cancellationToken);
        Assert.That(operatorQueue.Select(ticket => ticket.Id), Does.Contain(own.Id));
        Assert.That(operatorQueue.Select(ticket => ticket.Id), Does.Contain(other.Id));
        return own;
    }

    private static async Task CheckAssignmentRaceAndResolutionAsync(
        HttpClient client,
        TicketPayload ticket,
        LoginPayload author,
        LoginPayload firstOperator,
        LoginPayload secondOperator,
        CancellationToken cancellationToken)
    {
        var path = TicketPath(ticket.Id);
        var results = await Task.WhenAll(
            SendForStatusAsync(client, HttpMethod.Post, $"{path}/take", cancellationToken, firstOperator.AccessToken),
            SendForStatusAsync(client, HttpMethod.Post, $"{path}/take", cancellationToken, secondOperator.AccessToken));
        Assert.That(results, Is.EquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
        var winner = results[0] == HttpStatusCode.OK ? firstOperator : secondOperator;
        var otherOperator = results[0] == HttpStatusCode.OK ? secondOperator : firstOperator;

        var taken = await GetJsonAsync<TicketPayload>(client, path, author.AccessToken, cancellationToken);
        Assert.That(taken.Status, Is.EqualTo("InProgress"));
        Assert.That(taken.AssigneeId, Is.EqualTo(winner.User.Id));

        var resolution = new TicketStatusUpdate("Resolved");
        Assert.That(await SendForStatusAsync(client, HttpMethod.Patch, $"{path}/status", cancellationToken,
                otherOperator.AccessToken, resolution),
            Is.EqualTo(HttpStatusCode.Forbidden));
        using var response = await SendAsync(client, HttpMethod.Patch, $"{path}/status", cancellationToken,
            winner.AccessToken, resolution);
        var resolved = await ReadJsonAsync<TicketPayload>(response, HttpStatusCode.OK, cancellationToken);
        Assert.That(resolved.Status, Is.EqualTo("Resolved"));
        Assert.That(resolved.AssigneeId, Is.EqualTo(winner.User.Id));
        Assert.That(await GetJsonAsync<TicketPayload>(client, path, author.AccessToken, cancellationToken),
            Is.EqualTo(resolved));
    }

    private static async Task<LoginPayload> RegisterAndLoginEmployeeAsync(
        HttpClient client,
        Credentials credentials,
        CancellationToken cancellationToken)
    {
        using var registration = await SendAsync(
            client, HttpMethod.Post, "/api/auth/register", cancellationToken, body: credentials);
        var registered = await ReadJsonAsync<UserPayload>(registration, HttpStatusCode.Created, cancellationToken);
        Assert.That(registered.Id, Is.Not.EqualTo(Guid.Empty));
        Assert.That(registered.Username, Is.EqualTo(credentials.Username));
        Assert.That(registered.Role, Is.EqualTo("Employee"));

        var session = await LoginAsync(client, credentials, "Employee", cancellationToken);
        Assert.That(session.User, Is.EqualTo(registered));
        Assert.That(await GetJsonAsync<UserPayload>(client, ProfilePath, session.AccessToken, cancellationToken),
            Is.EqualTo(registered));
        return session;
    }

    private static async Task<LoginPayload> LoginAsync(
        HttpClient client,
        Credentials credentials,
        string role,
        CancellationToken cancellationToken)
    {
        using var response = await SendAsync(client, HttpMethod.Post, LoginPath, cancellationToken, body: credentials);
        var session = await ReadJsonAsync<LoginPayload>(response, HttpStatusCode.OK, cancellationToken);
        Assert.That(!string.IsNullOrWhiteSpace(session.AccessToken), Is.True, "Login must return a token.");
        Assert.That(session.ExpiresAtUtc, Is.GreaterThan(DateTimeOffset.UtcNow));
        Assert.That(session.User.Username, Is.EqualTo(credentials.Username));
        Assert.That(session.User.Role, Is.EqualTo(role));
        return session;
    }

    private static async Task<TicketPayload> CreateTicketAsync(
        HttpClient client,
        LoginPayload author,
        TicketDraft draft,
        CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            client, HttpMethod.Post, TicketsPath, cancellationToken, author.AccessToken, draft);
        var ticket = await ReadJsonAsync<TicketPayload>(response, HttpStatusCode.Created, cancellationToken);
        Assert.That(ticket.Id, Is.Not.EqualTo(Guid.Empty));
        Assert.That(ticket.Title, Is.EqualTo(draft.Title));
        Assert.That(ticket.Description, Is.EqualTo(draft.Description));
        Assert.That(ticket.AuthorId, Is.EqualTo(author.User.Id));
        Assert.That(ticket.AssigneeId, Is.Null);
        Assert.That(ticket.Status, Is.EqualTo("New"));
        var location = response.Headers.Location ?? throw new InvalidOperationException("Expected a ticket Location header.");
        Assert.That(location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString, Is.EqualTo(TicketPath(ticket.Id)));
        return ticket;
    }

    private static async Task<T> GetJsonAsync<T>(
        HttpClient client,
        string path,
        string accessToken,
        CancellationToken cancellationToken) where T : class
    {
        using var response = await SendAsync(client, HttpMethod.Get, path, cancellationToken, accessToken);
        return await ReadJsonAsync<T>(response, HttpStatusCode.OK, cancellationToken);
    }

    private static async Task<T> ReadJsonAsync<T>(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        CancellationToken cancellationToken) where T : class
    {
        Assert.That(response.StatusCode, Is.EqualTo(expectedStatus),
            $"Unexpected status for {response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.AbsolutePath}.");
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Expected a nonempty JSON response.");
    }

    private static async Task<HttpStatusCode> SendForStatusAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        CancellationToken cancellationToken,
        string? accessToken = null,
        object? body = null)
    {
        using var response = await SendAsync(client, method, path, cancellationToken, accessToken, body);
        return response.StatusCode;
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        CancellationToken cancellationToken,
        string? accessToken = null,
        object? body = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request, cancellationToken);
    }

    private static Task<RunningHttpApplication> StartIdentityAsync(
        IReadOnlyDictionary<string, string?> settings,
        Credentials bootstrapOperator,
        CancellationToken cancellationToken)
    {
        var identitySettings = new Dictionary<string, string?>(settings, StringComparer.OrdinalIgnoreCase)
        {
            ["BootstrapOperator:Username"] = bootstrapOperator.Username,
            ["BootstrapOperator:Password"] = bootstrapOperator.Password,
        };
        return RunningHttpApplication.StartAsync(IdentityProgram.BuildApplication(
            IntegrationTestHost.CreateBuilder(typeof(IdentityProgram), identitySettings)), cancellationToken);
    }

    private static Task<RunningHttpApplication> StartSupportAsync(
        IReadOnlyDictionary<string, string?> settings,
        CancellationToken cancellationToken)
    {
        return RunningHttpApplication.StartAsync(SupportProgram.BuildApplication(
            IntegrationTestHost.CreateBuilder(typeof(SupportProgram), settings)), cancellationToken);
    }

    private static string TicketPath(Guid id) => $"{TicketsPath}/{id:D}";

    private sealed record Credentials(string Username, string Password)
    {
        internal static Credentials Create(string prefix) => new(
            $"{prefix}-{Guid.NewGuid():N}", $"Test!{Convert.ToHexString(RandomNumberGenerator.GetBytes(16))}");
    }

    private sealed record UserPayload(Guid Id, string Username, string Role);

    private sealed record LoginPayload(string AccessToken, DateTimeOffset ExpiresAtUtc, UserPayload User);

    private sealed record TicketDraft(string Title, string Description);

    private sealed record TicketStatusUpdate(string Status);

    private sealed record TicketPayload(
        Guid Id,
        string Title,
        string Description,
        Guid AuthorId,
        Guid? AssigneeId,
        string Status);
}
