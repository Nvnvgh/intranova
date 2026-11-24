using IdentityService;
using IntraNova.Messaging;
using NotificationService;
using NUnit.Framework;

namespace IntraNova.UnitTests;

public sealed class NotificationRouterTests
{
    private static readonly Guid Author = Guid.NewGuid();
    private static readonly Guid Operator = Guid.NewGuid();
    private static readonly Guid Ticket = Guid.NewGuid();

    [Test]
    public void NewTicketGoesToAllOperators()
    {
        var drafts = NotificationRouter.Route(new TicketCreated(Guid.NewGuid(), Ticket, Author, DateTimeOffset.UtcNow, "VPN", "Critical"));

        Assert.That(drafts, Has.Count.EqualTo(1));
        Assert.That(drafts[0].RecipientRole, Is.EqualTo(NotificationRouter.OperatorRole));
        Assert.That(drafts[0].RecipientId, Is.Null);
        Assert.That(drafts[0].Message, Does.Contain("VPN").And.Contain("критический"));
    }

    [TestCase("Take", true, false)]
    [TestCase("Resolve", true, false)]
    [TestCase("Reopen", false, true)]
    [TestCase("Close", false, true)]
    public void StatusChangeNotifiesTheOtherSide(string action, bool authorNotified, bool assigneeNotified)
    {
        var changedBy = authorNotified ? Operator : Author;
        var drafts = NotificationRouter.Route(Changed(action, Operator, changedBy));

        Assert.That(drafts.Any(d => d.RecipientId == Author), Is.EqualTo(authorNotified));
        Assert.That(drafts.Any(d => d.RecipientId == Operator), Is.EqualTo(assigneeNotified));
        Assert.That(drafts.All(d => d.Kind == $"Ticket{action}"), Is.True);
    }

    [Test]
    public void AssignmentNotifiesNewAssigneeAndAuthorButNotTheDispatcher()
    {
        var dispatcher = Guid.NewGuid();
        var drafts = NotificationRouter.Route(Changed("Assign", Operator, dispatcher));
        Assert.That(drafts.Select(d => d.RecipientId), Is.EquivalentTo(new Guid?[] { Operator, Author }));

        var selfAssigned = NotificationRouter.Route(Changed("Assign", Operator, Operator));
        Assert.That(selfAssigned.Select(d => d.RecipientId), Is.EquivalentTo(new Guid?[] { Author }));
    }

    [Test]
    public void UnknownActionNotifiesNobody()
    {
        Assert.That(NotificationRouter.Route(Changed("Archive", Operator, Operator)), Is.Empty);
    }

    [Test]
    public void OverdueTicketGoesToAssigneeOrOperators()
    {
        var assigned = NotificationRouter.Route(new TicketOverdue(Guid.NewGuid(), Ticket, Author, Operator, "VPN", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
        var unassigned = NotificationRouter.Route(new TicketOverdue(Guid.NewGuid(), Ticket, Author, null, "VPN", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));

        Assert.That(assigned.Single().RecipientId, Is.EqualTo(Operator));
        Assert.That(unassigned.Single().RecipientRole, Is.EqualTo(NotificationRouter.OperatorRole));
    }

    [TestCase("Low", "низкий")]
    [TestCase("Normal", "обычный")]
    [TestCase("High", "высокий")]
    [TestCase("Critical", "критический")]
    public void PriorityDescriptions(string priority, string expected)
    {
        Assert.That(NotificationRouter.DescribePriority(priority), Is.EqualTo(expected));
    }

    private static TicketStatusChanged Changed(string action, Guid? assignee, Guid changedBy) => new(
        Guid.NewGuid(), Ticket, Author, "VPN", action, "InProgress", "Resolved", assignee, changedBy, DateTimeOffset.UtcNow);
}

public sealed class IdentityInputTests
{
    [TestCase("ivan.petrov", "ivan.petrov")]
    [TestCase("  op_1  ", "op_1")]
    [TestCase("ab", null)]
    [TestCase("иван", null)]
    [TestCase("has space", null)]
    [TestCase(null, null)]
    public void UsernameCleaning(string? input, string? expected)
    {
        Assert.That(IdentityInput.CleanUsername(input), Is.EqualTo(expected));
        Assert.That(IdentityInput.CleanUsername(new string('a', 51)), Is.Null);
    }

    [Test]
    public void PasswordRules()
    {
        Assert.Multiple(() =>
        {
            Assert.That(IdentityInput.IsValidNewPassword("correct-horse-battery"), Is.True);
            Assert.That(IdentityInput.IsValidNewPassword("short"), Is.False);
            Assert.That(IdentityInput.IsValidNewPassword(new string(' ', 20)), Is.False);
            Assert.That(IdentityInput.IsValidNewPassword(new string('x', 129)), Is.False);
            Assert.That(IdentityInput.IsValidNewPassword(null), Is.False);
        });
    }

    [Test]
    public void PasswordHashVerifies()
    {
        var passwords = new IdentityPasswords();
        var account = passwords.CreateAccount("operator", "correct-horse-battery", "Operator");

        Assert.That(account.Account.Role, Is.EqualTo("Operator"));
        Assert.That(account.PasswordHash, Does.Not.Contain("correct-horse-battery"));
        Assert.That(passwords.Verify(account, "correct-horse-battery"), Is.True);
        Assert.That(passwords.Verify(account, "wrong-password-123"), Is.False);
        Assert.That(passwords.Verify(null, "correct-horse-battery"), Is.False);
    }
}
