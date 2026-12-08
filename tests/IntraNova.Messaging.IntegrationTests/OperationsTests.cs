using System.Net;
using System.Net.Http.Json;
using Npgsql;
using NUnit.Framework;
using WorkerService.Jobs;
using IdentityProgram = IdentityService.Program;
using SupportProgram = SupportService.Program;

namespace IntraNova.Messaging.IntegrationTests;

/// <summary>Worker leases, poison outbox messages, correlation ids and rate limiting against real infrastructure.</summary>
public sealed class OperationsTests
{
    [Test]
    public async Task JobLeaseAllowsOneOwnerAndIsTakenOverAfterExpiry()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = timeout.Token;
        var settings = IntegrationTestHost.ReadSettings();
        await using var dataSource = NpgsqlDataSource.Create(settings["ConnectionStrings:Postgres"]!);
        await new WorkerSchemaInitializer(dataSource).StartAsync(ct);
        var leases = new JobLeaseStore(dataSource);

        var job = $"test-{Guid.NewGuid():N}";
        await leases.EnsureAsync(job, ct);
        Assert.That(await leases.TryAcquireAsync(job, "replica-a", TimeSpan.FromSeconds(30), ct), Is.EqualTo(0));
        Assert.That(await leases.TryAcquireAsync(job, "replica-b", TimeSpan.FromSeconds(30), ct), Is.Null,
            "A second replica must not run the job while the lease is held.");
        Assert.That(await leases.CompleteAsync(job, "replica-b", TimeSpan.Zero, 0, TimeSpan.FromHours(1), ct), Is.False,
            "Only the lease owner may complete the run.");
        Assert.That(await leases.CompleteAsync(job, "replica-a", TimeSpan.FromMilliseconds(5), 3, TimeSpan.FromHours(1), ct), Is.True);
        Assert.That(await leases.TryAcquireAsync(job, "replica-b", TimeSpan.FromSeconds(30), ct), Is.Null,
            "The next run is not due yet.");

        var crashed = $"test-{Guid.NewGuid():N}";
        await leases.EnsureAsync(crashed, ct);
        Assert.That(await leases.TryAcquireAsync(crashed, "replica-a", TimeSpan.FromMilliseconds(1), ct), Is.Not.Null);
        await Task.Delay(50, ct);
        Assert.That(await leases.TryAcquireAsync(crashed, "replica-b", TimeSpan.FromSeconds(30), ct), Is.Not.Null,
            "An expired lease (crashed replica) is taken over.");
        Assert.That(await leases.CompleteAsync(crashed, "replica-a", TimeSpan.Zero, 0, TimeSpan.FromHours(1), ct), Is.False,
            "The replica that lost its lease cannot complete the run.");

        await leases.FailAsync(crashed, "replica-b", TimeSpan.FromMilliseconds(2), "boom", TimeSpan.FromHours(1), ct);
        var state = (await leases.ListAsync(ct)).Single(item => item.Name == crashed);
        Assert.That(state.Status, Is.EqualTo("Failed"));
        Assert.That(state.Attempts, Is.EqualTo(1));
        Assert.That(state.LastError, Is.EqualTo("boom"));
        Assert.That(state.LockedBy, Is.Null);
    }

    [Test]
    public async Task PoisonOutboxMessageBecomesDeadAfterMaxAttempts()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = timeout.Token;
        var settings = IntegrationTestHost.ReadSettings();
        await using var support = await RunningHttpApplication.StartAsync(SupportProgram.BuildApplication(
            IntegrationTestHost.CreateBuilder(typeof(SupportProgram), settings)), ct);
        await using var dataSource = NpgsqlDataSource.Create(settings["ConnectionStrings:Postgres"]!);

        var id = Guid.NewGuid();
        await using (var insert = dataSource.CreateCommand("""
            INSERT INTO intranova_support.outbox_messages (id, message_type, payload, attempts)
            VALUES (@id, 'UnknownEvent', '{}', 9)
            """))
        {
            insert.Parameters.AddWithValue("id", id);
            await insert.ExecuteNonQueryAsync(ct);
        }

        (string Status, int Attempts, string? Error) row;
        do
        {
            await Task.Delay(250, ct);
            await using var select = dataSource.CreateCommand(
                "SELECT status, attempts, last_error FROM intranova_support.outbox_messages WHERE id = @id");
            select.Parameters.AddWithValue("id", id);
            await using var reader = await select.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            row = (reader.GetString(0), reader.GetInt32(1), reader.IsDBNull(2) ? null : reader.GetString(2));
        }
        while (row.Status is "Pending" or "Processing");

        Assert.That(row.Status, Is.EqualTo("Dead"));
        Assert.That(row.Attempts, Is.EqualTo(10));
        Assert.That(row.Error, Does.Contain("Unknown outbox message type"));
    }

    [Test]
    public async Task SignInIsRateLimitedAndResponsesCarryCorrelationId()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = timeout.Token;
        var settings = new Dictionary<string, string?>(IntegrationTestHost.ReadSettings(), StringComparer.OrdinalIgnoreCase)
        {
            ["RateLimiting:AuthPermitsPerMinute"] = "2",
        };
        await using var identity = await RunningHttpApplication.StartAsync(IdentityProgram.BuildApplication(
            IntegrationTestHost.CreateBuilder(typeof(IdentityProgram), settings)), ct);

        var credentials = new { username = $"nobody-{Guid.NewGuid():N}"[..30], password = "wrong-password-123" };
        var statuses = new List<HttpStatusCode>();
        HttpResponseMessage? last = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            last?.Dispose();
            last = await identity.Client.PostAsJsonAsync("/api/auth/login", credentials, ct);
            statuses.Add(last.StatusCode);
        }

        using (last)
        {
            Assert.That(statuses, Is.EqualTo(new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests }));
            Assert.That(last!.Headers.RetryAfter, Is.Not.Null);
            Assert.That(Guid.TryParse(last.Headers.GetValues("X-Correlation-Id").Single(), out _), Is.True);
        }

        using var health = await identity.Client.GetAsync(new Uri("/health/live", UriKind.Relative), ct);
        Assert.That(health.StatusCode, Is.EqualTo(HttpStatusCode.OK), "Health probes are never rate limited.");
    }
}
