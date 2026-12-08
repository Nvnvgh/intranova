using IntraNova.Common.Application;
using NUnit.Framework;
using SupportService;
using SupportService.Outbox;

namespace IntraNova.UnitTests;

public sealed class TicketSlaTests
{
    private static readonly DateTime CreatedAt = new(2026, 11, 24, 9, 0, 0, DateTimeKind.Utc);

    [TestCase(TicketPriorities.Critical, 4)]
    [TestCase(TicketPriorities.High, 24)]
    [TestCase(TicketPriorities.Normal, 72)]
    [TestCase(TicketPriorities.Low, 120)]
    public void DeadlineDependsOnPriority(string priority, int hours)
    {
        Assert.That(TicketSla.CalculateDueAt(CreatedAt, priority), Is.EqualTo(CreatedAt.AddHours(hours)));
        Assert.That(TicketSla.CalculateDueAt(CreatedAt, priority).Kind, Is.EqualTo(DateTimeKind.Utc));
    }

    [Test]
    public void UnknownPriorityHasNoDeadline()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TicketSla.ResolutionTime("Urgent"));
    }

    [Test]
    public void OpenTicketIsOverdueAfterDeadline()
    {
        var dueAt = CreatedAt.AddHours(4);
        Assert.Multiple(() =>
        {
            Assert.That(TicketSla.IsOverdue(TicketStatuses.New, dueAt, null, dueAt.AddMinutes(-1)), Is.False);
            Assert.That(TicketSla.IsOverdue(TicketStatuses.New, dueAt, null, dueAt.AddMinutes(1)), Is.True);
            Assert.That(TicketSla.IsOverdue(TicketStatuses.InProgress, dueAt, null, dueAt.AddMinutes(1)), Is.True);
        });
    }

    [Test]
    public void FinishedTicketIsOverdueOnlyWhenResolvedLate()
    {
        var dueAt = CreatedAt.AddHours(4);
        var muchLater = dueAt.AddDays(10);
        Assert.Multiple(() =>
        {
            Assert.That(TicketSla.IsOverdue(TicketStatuses.Resolved, dueAt, dueAt.AddMinutes(-5), muchLater), Is.False);
            Assert.That(TicketSla.IsOverdue(TicketStatuses.Closed, dueAt, dueAt.AddMinutes(5), muchLater), Is.True);
            Assert.That(TicketSla.IsOverdue(TicketStatuses.Closed, dueAt, null, muchLater), Is.False);
        });
    }

    [Test]
    public void ExplicitDeadlineMustBeInTheNearFuture()
    {
        var now = CreatedAt;
        Assert.Multiple(() =>
        {
            Assert.That(TicketSla.IsValidExplicitDeadline(new DateTimeOffset(now.AddHours(1)), now), Is.True);
            Assert.That(TicketSla.IsValidExplicitDeadline(new DateTimeOffset(now.AddMinutes(-1)), now), Is.False);
            Assert.That(TicketSla.IsValidExplicitDeadline(new DateTimeOffset(now.AddDays(366)), now), Is.False);
            Assert.That(TicketSla.IsValidExplicitDeadline(new DateTimeOffset(now.AddHours(3)).ToOffset(TimeSpan.FromHours(3)), now), Is.True);
        });
    }

    [Test]
    public void TicketExposesOverdueFlag()
    {
        var overdue = NewTicket(TicketStatuses.InProgress, DateTime.UtcNow.AddMinutes(-1), null);
        var onTime = NewTicket(TicketStatuses.InProgress, DateTime.UtcNow.AddHours(1), null);
        Assert.That(overdue.IsOverdue, Is.True);
        Assert.That(onTime.IsOverdue, Is.False);
    }

    [TestCase("low", TicketPriorities.Low)]
    [TestCase(" HIGH ", TicketPriorities.High)]
    [TestCase("Critical", TicketPriorities.Critical)]
    [TestCase("normal", TicketPriorities.Normal)]
    [TestCase("1", null)]
    [TestCase("urgent", null)]
    [TestCase("", null)]
    [TestCase(null, null)]
    public void PriorityParsing(string? input, string? expected)
    {
        Assert.That(TicketPriorities.Parse(input), Is.EqualTo(expected));
    }

    [Test]
    public void OpenStatuses()
    {
        Assert.That(TicketStatuses.All.Where(TicketStatuses.IsOpen), Is.EqualTo(new[] { TicketStatuses.New, TicketStatuses.InProgress }));
    }

    [TestCase(0, 0)]
    [TestCase(1, 2)]
    [TestCase(3, 8)]
    [TestCase(8, 256)]
    [TestCase(9, 300)]
    [TestCase(1000, 300)]
    public void OutboxRetryBackoffIsExponentialAndCapped(int attempts, int expectedSeconds)
    {
        Assert.That(OutboxRetryPolicy.DelayAfter(attempts), Is.EqualTo(TimeSpan.FromSeconds(expectedSeconds)));
    }

    [TestCase("abc-123", true)]
    [TestCase("", false)]
    [TestCase("has space", false)]
    [TestCase("кириллица", false)]
    public void IdempotencyKeyValidation(string key, bool valid)
    {
        Assert.That(TicketsController.IsValidIdempotencyKey(key), Is.EqualTo(valid));
        Assert.That(TicketsController.IsValidIdempotencyKey(new string('k', 101)), Is.False);
    }

    [Test]
    public void ExceptionsMapToProblemStatuses()
    {
        Assert.Multiple(() =>
        {
            Assert.That(GlobalExceptionHandler.Classify(new TimeoutException(), false).Status, Is.EqualTo(503));
            Assert.That(GlobalExceptionHandler.Classify(new OperationCanceledException(), true).Status, Is.EqualTo(499));
            Assert.That(GlobalExceptionHandler.Classify(new OperationCanceledException(), false).Status, Is.EqualTo(500));
            Assert.That(GlobalExceptionHandler.Classify(new Microsoft.AspNetCore.Http.BadHttpRequestException("bad"), false).Status,
                Is.EqualTo(400));
            Assert.That(GlobalExceptionHandler.Classify(new InvalidOperationException(), false).Status, Is.EqualTo(500));
        });
    }

    private static Ticket NewTicket(string status, DateTime dueAt, DateTime? resolvedAt) => new(
        Guid.NewGuid(), "Title", "Description", TicketPriorities.Normal, status, Guid.NewGuid(), "author",
        Guid.NewGuid(), "operator", DateTime.UtcNow.AddDays(-1), DateTime.UtcNow, dueAt, resolvedAt);
}
