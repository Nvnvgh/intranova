using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using IntraNova.Common.Application;
using IntraNova.Common.Observability;
using NotificationService.Realtime;
using NUnit.Framework;
using OpenTelemetry.Trace;
using SupportService.Outbox;
using WorkerService.Jobs;

namespace IntraNova.UnitTests;

public sealed class OperationsUnitTests
{
    [Test]
    public void OverdueEventIdIsStablePerTicketDeadline()
    {
        var ticket = Guid.NewGuid();
        var dueAt = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);

        Assert.That(OverdueEventId.For(ticket, dueAt), Is.EqualTo(OverdueEventId.For(ticket, dueAt)),
            "A repeated run must publish the same id so the consumer can drop the duplicate.");
        Assert.That(OverdueEventId.For(ticket, dueAt.AddHours(1)), Is.Not.EqualTo(OverdueEventId.For(ticket, dueAt)),
            "A new deadline is a new overdue event.");
        Assert.That(OverdueEventId.For(Guid.NewGuid(), dueAt), Is.Not.EqualTo(OverdueEventId.For(ticket, dueAt)));
        Assert.That(OverdueEventId.For(ticket, dueAt).ToString()[14], Is.EqualTo('5'), "Name-based (version 5 style) GUID.");
    }

    [TestCase(1, 30, 30)]
    [TestCase(1, 1, 5)]
    [TestCase(2, 1, 10)]
    [TestCase(4, 1, 40)]
    [TestCase(20, 1, 300)]
    [TestCase(0, 1, 5)]
    public void JobRetryDelayBacksOffAndRespectsInterval(int failures, int intervalSeconds, int expectedSeconds)
    {
        Assert.That(JobSchedule.RetryDelay(failures, TimeSpan.FromSeconds(intervalSeconds)),
            Is.EqualTo(TimeSpan.FromSeconds(expectedSeconds)));
    }

    [TestCase(1, OutboxStatuses.Pending)]
    [TestCase(9, OutboxStatuses.Pending)]
    [TestCase(10, OutboxStatuses.Dead)]
    [TestCase(15, OutboxStatuses.Dead)]
    public void OutboxMessageBecomesDeadAfterMaxAttempts(int failures, string expected)
    {
        Assert.That(OutboxRetryPolicy.StatusAfterFailure(failures), Is.EqualTo(expected));
    }

    [Test]
    public void CorrelationIdIsParsedOrCreatedAndScoped()
    {
        var incoming = Guid.NewGuid();
        Assert.That(CorrelationContext.ParseOrCreate(incoming.ToString()), Is.EqualTo(incoming));
        Assert.That(CorrelationContext.ParseOrCreate("not-a-guid"), Is.Not.EqualTo(Guid.Empty));
        Assert.That(CorrelationContext.ParseOrCreate(Guid.Empty.ToString()), Is.Not.EqualTo(Guid.Empty));
        Assert.That(CorrelationContext.ParseOrCreate(null), Is.Not.EqualTo(Guid.Empty));

        var outer = Guid.NewGuid();
        var inner = Guid.NewGuid();
        using (CorrelationContext.Begin(outer))
        {
            using (CorrelationContext.Begin(inner))
            {
                Assert.That(CorrelationContext.Current, Is.EqualTo(inner));
            }

            Assert.That(CorrelationContext.Current, Is.EqualTo(outer), "The previous id is restored.");
        }

        Assert.That(CorrelationContext.Current, Is.Null);
    }

    [Test]
    public void RateLimitPartitionsByUserOrAddress()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "42")], "Bearer"));
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        Assert.That(RateLimitingDefaults.PartitionKey(user, IPAddress.Loopback), Is.EqualTo("user:42"));
        Assert.That(RateLimitingDefaults.PartitionKey(anonymous, IPAddress.Parse("10.0.0.7")), Is.EqualTo("ip:10.0.0.7"));
        Assert.That(RateLimitingDefaults.PartitionKey(null, null), Is.EqualTo("ip:unknown"));
    }

    [Test]
    public void OrphanClientSpansAreDropped()
    {
        var sampler = new SkipOrphanClientSpansSampler();
        var parent = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);

        Assert.Multiple(() =>
        {
            Assert.That(Decide(sampler, default, ActivityKind.Client), Is.EqualTo(SamplingDecision.Drop), "A background SQL poll.");
            Assert.That(Decide(sampler, parent, ActivityKind.Client), Is.EqualTo(SamplingDecision.RecordAndSample), "SQL inside a request.");
            Assert.That(Decide(sampler, default, ActivityKind.Server), Is.EqualTo(SamplingDecision.RecordAndSample), "An incoming request.");
            Assert.That(Decide(sampler, default, ActivityKind.Internal), Is.EqualTo(SamplingDecision.RecordAndSample), "A job run.");
        });
    }

    private static SamplingDecision Decide(Sampler sampler, ActivityContext parent, ActivityKind kind) =>
        sampler.ShouldSample(new SamplingParameters(parent, ActivityTraceId.CreateRandom(), "span", kind)).Decision;

    [Test]
    public void FeatureFlagsAreOnByDefault()
    {
        var flags = new FeatureFlags();
        Assert.That(flags.RateLimiting && flags.RealtimeNotifications && flags.SlaMonitor, Is.True);
    }

    [Test]
    public void NotificationsGoToUserOrRoleGroups()
    {
        var user = Guid.NewGuid();
        Assert.Multiple(() =>
        {
            Assert.That(NotificationGroups.For(user, null), Is.EqualTo($"user:{user:D}"));
            Assert.That(NotificationGroups.For(user, "Operator"), Is.EqualTo($"user:{user:D}"), "A personal recipient wins.");
            Assert.That(NotificationGroups.For(null, "Operator"), Is.EqualTo("role:Operator"));
            Assert.That(NotificationGroups.For(Guid.Empty, " "), Is.Null);
            Assert.That(NotificationGroups.For(null, null), Is.Null);
        });
    }
}
