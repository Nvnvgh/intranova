using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR.Client;
using Npgsql;
using NUnit.Framework;
using IdentityProgram = IdentityService.Program;
using NotificationProgram = NotificationService.Program;
using SupportProgram = SupportService.Program;
using WorkerProgram = WorkerService.Program;

namespace IntraNova.Messaging.IntegrationTests;

/// <summary>
/// End-to-end helpdesk scenario across IdentityService, SupportService, RabbitMQ, WorkerService and NotificationService (SignalR):
/// priorities and deadlines, assignment to a chosen operator, the full status cycle, comments, history,
/// idempotent creation, overdue detection and notifications delivered through the outbox.
/// </summary>
public sealed class TicketLifecycleTests
{
    private static readonly string[] ExpectedCommentRoles = ["Employee", "Operator"];
    private static readonly string[] ExpectedHistory = ["Create", "Assign", "Resolve", "Reopen", "Resolve", "Close"];

    [Test]
    public async Task TicketGoesThroughAssignmentDeadlinesAndStatusesWithNotifications()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct = timeout.Token;
        var settings = IntegrationTestHost.ReadSettings();
        var dispatcherCredentials = NewCredentials("dispatcher");

        var identitySettings = new Dictionary<string, string?>(settings, StringComparer.OrdinalIgnoreCase)
        {
            ["BootstrapOperator:Username"] = dispatcherCredentials.Username,
            ["BootstrapOperator:Password"] = dispatcherCredentials.Password,
        };
        await using var identity = await RunningHttpApplication.StartAsync(IdentityProgram.BuildApplication(
            IntegrationTestHost.CreateBuilder(typeof(IdentityProgram), identitySettings)), ct);
        await using var notification = await RunningHttpApplication.StartAsync(NotificationProgram.BuildApplication(
            IntegrationTestHost.CreateBuilder(typeof(NotificationProgram), settings)), ct);
        var supportSettings = new Dictionary<string, string?>(settings, StringComparer.OrdinalIgnoreCase)
        {
            ["Services:IdentityUrl"] = identity.Client.BaseAddress!.ToString(),
        };
        await using var support = await RunningHttpApplication.StartAsync(SupportProgram.BuildApplication(
            IntegrationTestHost.CreateBuilder(typeof(SupportProgram), supportSettings)), ct);

        // The worker starts after SupportService has created the tickets and outbox tables it reads.
        var workerSettings = new Dictionary<string, string?>(settings, StringComparer.OrdinalIgnoreCase)
        {
            ["Worker:SlaCheckIntervalSeconds"] = "1",
        };
        await using var worker = await RunningHttpApplication.StartAsync(WorkerProgram.BuildApplication(
            IntegrationTestHost.CreateBuilder(typeof(WorkerProgram), workerSettings)), ct);

        // Accounts: the bootstrap operator adds a colleague; an employee registers.
        var dispatcher = await LoginAsync(identity.Client, dispatcherCredentials, ct);
        var engineerCredentials = NewCredentials("engineer");
        using (var created = await SendAsync(identity.Client, HttpMethod.Post, "/api/users/operators", dispatcher.AccessToken, engineerCredentials, ct))
        {
            Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        }

        var engineer = await LoginAsync(identity.Client, engineerCredentials, ct);
        var employeeCredentials = NewCredentials("employee");
        using (var registered = await SendAsync(identity.Client, HttpMethod.Post, "/api/auth/register", null, employeeCredentials, ct))
        {
            Assert.That(registered.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        }

        var employee = await LoginAsync(identity.Client, employeeCredentials, ct);
        Assert.That(await StatusAsync(identity.Client, HttpMethod.Get, "/api/users?role=Operator", employee.AccessToken, null, ct),
            Is.EqualTo(HttpStatusCode.Forbidden));
        var operators = await ReadAsync<UserPayload[]>(identity.Client, HttpMethod.Get, "/api/users?role=Operator", dispatcher.AccessToken, null, HttpStatusCode.OK, ct);
        Assert.That(operators.Select(user => user.Id), Is.SupersetOf(new[] { dispatcher.User.Id, engineer.User.Id }));

        // Creation with priority, deadline and an idempotency key.
        Assert.That(await StatusAsync(support.Client, HttpMethod.Post, "/api/tickets", employee.AccessToken,
                new { title = "VPN", description = "No VPN", priority = "Urgent" }, ct),
            Is.EqualTo(HttpStatusCode.BadRequest));
        var draft = new { title = "VPN does not connect", description = "Error 809 since the morning.", priority = "High" };
        var idempotencyKey = Guid.NewGuid().ToString("N");
        var ticket = await ReadAsync<TicketPayload>(support.Client, HttpMethod.Post, "/api/tickets", employee.AccessToken, draft,
            HttpStatusCode.Created, ct, idempotencyKey);
        var repeated = await ReadAsync<TicketPayload>(support.Client, HttpMethod.Post, "/api/tickets", employee.AccessToken, draft,
            HttpStatusCode.OK, ct, idempotencyKey);
        Assert.That(repeated.Id, Is.EqualTo(ticket.Id), "A retried request must not create a duplicate.");
        Assert.That(ticket.Priority, Is.EqualTo("High"));
        Assert.That(ticket.DueAt - ticket.CreatedAt, Is.EqualTo(TimeSpan.FromDays(1)));
        Assert.That(ticket.IsOverdue, Is.False);
        Assert.That(ticket.AuthorName, Is.EqualTo(employeeCredentials.Username));

        // Operators are told about the new ticket through the outbox, RabbitMQ, WorkerService and NotificationService.
        await WaitForNotificationAsync(notification.Client, engineer.AccessToken, "TicketCreated", ticket.Id, ct);

        // Assignment: only to an existing operator.
        var ticketPath = $"/api/tickets/{ticket.Id:D}";
        Assert.That(await StatusAsync(support.Client, HttpMethod.Post, $"{ticketPath}/assign", dispatcher.AccessToken,
                new { assigneeId = employee.User.Id }, ct),
            Is.EqualTo(HttpStatusCode.BadRequest));

        // The engineer is connected to the SignalR hub and gets the assignment pushed in real time,
        // carrying the correlation id of the HTTP request that caused it.
        var pushes = Channel.CreateUnbounded<RealtimePayload>();
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(notification.Client.BaseAddress!, "hubs/notifications"),
                options => options.AccessTokenProvider = () => Task.FromResult<string?>(engineer.AccessToken))
            .Build();
        hub.On<RealtimePayload>("notification", payload => pushes.Writer.TryWrite(payload));
        await hub.StartAsync(ct);

        var correlationId = Guid.NewGuid();
        using var assignRequest = new HttpRequestMessage(HttpMethod.Post, new Uri($"{ticketPath}/assign", UriKind.Relative))
        {
            Content = JsonContent.Create(new { assigneeId = engineer.User.Id })
        };
        assignRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", dispatcher.AccessToken);
        assignRequest.Headers.Add("X-Correlation-Id", correlationId.ToString());
        using var assignResponse = await support.Client.SendAsync(assignRequest, ct);
        Assert.That(assignResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(assignResponse.Headers.GetValues("X-Correlation-Id").Single(), Is.EqualTo(correlationId.ToString()));
        var assigned = await assignResponse.Content.ReadFromJsonAsync<TicketPayload>(ct)
            ?? throw new InvalidOperationException("Empty assignment response.");

        using (var pushTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            pushTimeout.CancelAfter(TimeSpan.FromSeconds(45));
            RealtimePayload push;
            do
            {
                push = await pushes.Reader.ReadAsync(pushTimeout.Token);
            }
            while (push.Kind != "TicketAssign" || push.TicketId != ticket.Id);

            Assert.That(push.CorrelationId, Is.EqualTo(correlationId), "The correlation id must travel HTTP → outbox → RabbitMQ → Worker → SignalR.");
            Assert.That(push.TraceId, Is.Not.Null.And.Not.Empty);
        }

        Assert.That(assigned.Status, Is.EqualTo("InProgress"));
        Assert.That(assigned.AssigneeId, Is.EqualTo(engineer.User.Id));
        Assert.That(assigned.AssigneeName, Is.EqualTo(engineerCredentials.Username));
        await WaitForNotificationAsync(notification.Client, engineer.AccessToken, "TicketAssign", ticket.Id, ct);

        // Only the assignee resolves; the author reopens, then confirms and closes.
        Assert.That(await StatusAsync(support.Client, HttpMethod.Patch, $"{ticketPath}/status", dispatcher.AccessToken,
                new { status = "Resolved" }, ct),
            Is.EqualTo(HttpStatusCode.Forbidden));
        await ReadAsync<TicketPayload>(support.Client, HttpMethod.Patch, $"{ticketPath}/status", engineer.AccessToken,
            new { status = "Resolved" }, HttpStatusCode.OK, ct);
        await WaitForNotificationAsync(notification.Client, employee.AccessToken, "TicketResolve", ticket.Id, ct);

        var reopened = await ReadAsync<TicketPayload>(support.Client, HttpMethod.Patch, $"{ticketPath}/status", employee.AccessToken,
            new { status = "InProgress" }, HttpStatusCode.OK, ct);
        Assert.That(reopened.Status, Is.EqualTo("InProgress"));
        Assert.That(reopened.ResolvedAt, Is.Null);

        await ReadAsync<CommentPayload>(support.Client, HttpMethod.Post, $"{ticketPath}/comments", employee.AccessToken,
            new { body = "Still failing after the reboot." }, HttpStatusCode.Created, ct);
        await ReadAsync<CommentPayload>(support.Client, HttpMethod.Post, $"{ticketPath}/comments", engineer.AccessToken,
            new { body = "Certificate renewed, please retry." }, HttpStatusCode.Created, ct);

        await ReadAsync<TicketPayload>(support.Client, HttpMethod.Patch, $"{ticketPath}/status", engineer.AccessToken,
            new { status = "Resolved" }, HttpStatusCode.OK, ct);
        var closed = await ReadAsync<TicketPayload>(support.Client, HttpMethod.Patch, $"{ticketPath}/status", employee.AccessToken,
            new { status = "Closed" }, HttpStatusCode.OK, ct);
        Assert.That(closed.Status, Is.EqualTo("Closed"));
        Assert.That(closed.ResolvedAt, Is.Not.Null);
        Assert.That(await StatusAsync(support.Client, HttpMethod.Post, $"{ticketPath}/comments", employee.AccessToken,
                new { body = "Thanks" }, ct),
            Is.EqualTo(HttpStatusCode.Conflict));

        var comments = await ReadAsync<CommentPayload[]>(support.Client, HttpMethod.Get, $"{ticketPath}/comments", employee.AccessToken, null, HttpStatusCode.OK, ct);
        Assert.That(comments.Select(comment => comment.AuthorRole), Is.EqualTo(ExpectedCommentRoles));
        var history = await ReadAsync<HistoryPayload[]>(support.Client, HttpMethod.Get, $"{ticketPath}/history", employee.AccessToken, null, HttpStatusCode.OK, ct);
        Assert.That(history.Select(entry => entry.Action),
            Is.EqualTo(ExpectedHistory));

        // Deadline control: an operator changes priority, then the SLA monitor reports an overdue ticket once.
        var second = await ReadAsync<TicketPayload>(support.Client, HttpMethod.Post, "/api/tickets", employee.AccessToken,
            new { title = "Printer jammed", description = "Floor 3 printer." }, HttpStatusCode.Created, ct);
        Assert.That(second.Priority, Is.EqualTo("Normal"));
        var secondPath = $"/api/tickets/{second.Id:D}";
        Assert.That(await StatusAsync(support.Client, HttpMethod.Patch, $"{secondPath}/deadline", dispatcher.AccessToken,
                new { priority = "Low", dueAt = DateTimeOffset.UtcNow.AddHours(-1) }, ct),
            Is.EqualTo(HttpStatusCode.BadRequest));
        var critical = await ReadAsync<TicketPayload>(support.Client, HttpMethod.Patch, $"{secondPath}/deadline", dispatcher.AccessToken,
            new { priority = "Critical" }, HttpStatusCode.OK, ct);
        Assert.That(critical.DueAt - critical.CreatedAt, Is.EqualTo(TimeSpan.FromHours(4)));

        await MoveDeadlineIntoPastAsync(settings["ConnectionStrings:Postgres"]!, second.Id, ct);
        var overdue = await ReadAsync<TicketPayload[]>(support.Client, HttpMethod.Get, "/api/tickets?overdue=true", dispatcher.AccessToken, null, HttpStatusCode.OK, ct);
        Assert.That(overdue.Select(item => item.Id), Does.Contain(second.Id));
        Assert.That(overdue.Single(item => item.Id == second.Id).IsOverdue, Is.True);
        await WaitForNotificationAsync(notification.Client, dispatcher.AccessToken, "TicketOverdue", second.Id, ct);

        // Notifications can be marked as read.
        using (var readAll = await SendAsync(notification.Client, HttpMethod.Post, "/api/notifications/read-all", employee.AccessToken, null, ct))
        {
            Assert.That(readAll.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        }

        var feed = await ReadAsync<NotificationFeed>(notification.Client, HttpMethod.Get, "/api/notifications", employee.AccessToken, null, HttpStatusCode.OK, ct);
        Assert.That(feed.UnreadCount, Is.Zero);
        Assert.That(feed.Items, Is.Not.Empty);
    }

    private static async Task MoveDeadlineIntoPastAsync(string connectionString, Guid ticketId, CancellationToken ct)
    {
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var command = dataSource.CreateCommand(
            "UPDATE intranova_support.tickets SET due_at = statement_timestamp() - interval '1 minute' WHERE id = @id");
        command.Parameters.AddWithValue("id", ticketId);
        Assert.That(await command.ExecuteNonQueryAsync(ct), Is.EqualTo(1));
    }

    private static async Task WaitForNotificationAsync(HttpClient client, string token, string kind, Guid ticketId, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(45);
        while (true)
        {
            var feed = await ReadAsync<NotificationFeed>(client, HttpMethod.Get, "/api/notifications", token, null, HttpStatusCode.OK, ct);
            if (feed.Items.Any(item => item.Kind == kind && item.TicketId == ticketId))
            {
                Assert.That(feed.UnreadCount, Is.GreaterThan(0));
                return;
            }

            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"No {kind} notification arrived for ticket {ticketId}.");
            }

            await Task.Delay(250, ct);
        }
    }

    private static async Task<LoginPayload> LoginAsync(HttpClient client, Credentials credentials, CancellationToken ct) =>
        await ReadAsync<LoginPayload>(client, HttpMethod.Post, "/api/auth/login", null, credentials, HttpStatusCode.OK, ct);

    private static async Task<T> ReadAsync<T>(
        HttpClient client,
        HttpMethod method,
        string path,
        string? token,
        object? body,
        HttpStatusCode expected,
        CancellationToken ct,
        string? idempotencyKey = null) where T : class
    {
        using var response = await SendAsync(client, method, path, token, body, ct, idempotencyKey);
        Assert.That(response.StatusCode, Is.EqualTo(expected), $"{method} {path}: {await response.Content.ReadAsStringAsync(ct)}");
        return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new InvalidOperationException("Empty response.");
    }

    private static async Task<HttpStatusCode> StatusAsync(
        HttpClient client, HttpMethod method, string path, string? token, object? body, CancellationToken ct)
    {
        using var response = await SendAsync(client, method, path, token, body, ct);
        return response.StatusCode;
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string? token,
        object? body,
        CancellationToken ct,
        string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request, ct);
    }

    private static Credentials NewCredentials(string prefix) => new(
        $"{prefix}-{Guid.NewGuid():N}"[..40], $"Test!{Convert.ToHexString(RandomNumberGenerator.GetBytes(16))}");

    private sealed record Credentials(string Username, string Password);

    private sealed record UserPayload(Guid Id, string Username, string Role);

    private sealed record LoginPayload(string AccessToken, DateTimeOffset ExpiresAtUtc, UserPayload User);

    private sealed record TicketPayload(
        Guid Id,
        string Title,
        string Priority,
        string Status,
        Guid AuthorId,
        string? AuthorName,
        Guid? AssigneeId,
        string? AssigneeName,
        DateTime CreatedAt,
        DateTime DueAt,
        DateTime? ResolvedAt,
        bool IsOverdue);

    private sealed record CommentPayload(Guid Id, string AuthorRole, string Body);

    private sealed record HistoryPayload(string Action, string? FromStatus, string ToStatus);

    private sealed record NotificationItem(Guid Id, string Kind, Guid TicketId, string Message, bool IsRead);

    private sealed record NotificationFeed(NotificationItem[] Items, int UnreadCount);

    private sealed record RealtimePayload(Guid Id, string Kind, Guid TicketId, string Message, string? TraceId, Guid? CorrelationId);
}
