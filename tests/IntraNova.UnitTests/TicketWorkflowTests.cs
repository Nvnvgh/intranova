using NUnit.Framework;
using SupportService;

namespace IntraNova.UnitTests;

public sealed class TicketWorkflowTests
{
    private static readonly Guid AuthorId = Guid.NewGuid();
    private static readonly TicketActor Author = new(AuthorId, "employee", IsOperator: false);
    private static readonly TicketActor OtherEmployee = new(Guid.NewGuid(), "other", IsOperator: false);
    private static readonly TicketActor Operator = new(Guid.NewGuid(), "operator", IsOperator: true);
    private static readonly TicketActor SecondOperator = new(Guid.NewGuid(), "operator-2", IsOperator: true);

    [Test]
    public void OperatorTakesNewTicket()
    {
        var decision = TicketWorkflow.Decide(TicketStatuses.New, AuthorId, null, TicketAction.Take, Operator);

        Assert.That(decision.IsAllowed, Is.True);
        Assert.That(decision.NewStatus, Is.EqualTo(TicketStatuses.InProgress));
        Assert.That(decision.NewAssigneeId, Is.EqualTo(Operator.Id));
    }

    [TestCase(TicketStatuses.InProgress)]
    [TestCase(TicketStatuses.Resolved)]
    [TestCase(TicketStatuses.Closed)]
    public void OnlyNewTicketCanBeTaken(string status)
    {
        var decision = TicketWorkflow.Decide(status, AuthorId, SecondOperator.Id, TicketAction.Take, Operator);
        Assert.That(decision.Outcome, Is.EqualTo(TicketDecisionOutcome.InvalidState));
    }

    [Test]
    public void EmployeeCannotTakeTicket()
    {
        var decision = TicketWorkflow.Decide(TicketStatuses.New, AuthorId, null, TicketAction.Take, Author);
        Assert.That(decision.Outcome, Is.EqualTo(TicketDecisionOutcome.NotAssignee));
    }

    [TestCase(TicketStatuses.New)]
    [TestCase(TicketStatuses.InProgress)]
    public void OperatorAssignsOpenTicketToColleague(string status)
    {
        Guid? current = status == TicketStatuses.New ? null : Operator.Id;
        var decision = TicketWorkflow.Decide(status, AuthorId, current, TicketAction.Assign, Operator, SecondOperator.Id);

        Assert.That(decision.IsAllowed, Is.True);
        Assert.That(decision.NewStatus, Is.EqualTo(TicketStatuses.InProgress));
        Assert.That(decision.NewAssigneeId, Is.EqualTo(SecondOperator.Id));
    }

    [Test]
    public void AssigningTheCurrentAssigneeAgainIsRejected()
    {
        var decision = TicketWorkflow.Decide(
            TicketStatuses.InProgress, AuthorId, SecondOperator.Id, TicketAction.Assign, Operator, SecondOperator.Id);
        Assert.That(decision.Outcome, Is.EqualTo(TicketDecisionOutcome.AlreadyAssigned));
    }

    [TestCase(TicketStatuses.Resolved)]
    [TestCase(TicketStatuses.Closed)]
    public void FinishedTicketCannotBeAssigned(string status)
    {
        var decision = TicketWorkflow.Decide(status, AuthorId, Operator.Id, TicketAction.Assign, Operator, SecondOperator.Id);
        Assert.That(decision.Outcome, Is.EqualTo(TicketDecisionOutcome.InvalidState));
    }

    [Test]
    public void AssignRequiresOperatorAndTarget()
    {
        Assert.Multiple(() =>
        {
            Assert.That(TicketWorkflow.Decide(TicketStatuses.New, AuthorId, null, TicketAction.Assign, Author, Operator.Id).Outcome,
                Is.EqualTo(TicketDecisionOutcome.NotAssignee));
            Assert.That(TicketWorkflow.Decide(TicketStatuses.New, AuthorId, null, TicketAction.Assign, Operator).Outcome,
                Is.EqualTo(TicketDecisionOutcome.NotAssignee));
            Assert.That(TicketWorkflow.Decide(TicketStatuses.New, AuthorId, null, TicketAction.Assign, Operator, Guid.Empty).Outcome,
                Is.EqualTo(TicketDecisionOutcome.NotAssignee));
        });
    }

    [Test]
    public void AssigneeResolvesTicketInProgress()
    {
        var decision = TicketWorkflow.Decide(TicketStatuses.InProgress, AuthorId, Operator.Id, TicketAction.Resolve, Operator);

        Assert.That(decision.IsAllowed, Is.True);
        Assert.That(decision.NewStatus, Is.EqualTo(TicketStatuses.Resolved));
        Assert.That(decision.NewAssigneeId, Is.EqualTo(Operator.Id));
    }

    [Test]
    public void OnlyAssigneeCanResolve()
    {
        Assert.Multiple(() =>
        {
            Assert.That(TicketWorkflow.Decide(TicketStatuses.InProgress, AuthorId, Operator.Id, TicketAction.Resolve, SecondOperator).Outcome,
                Is.EqualTo(TicketDecisionOutcome.NotAssignee));
            Assert.That(TicketWorkflow.Decide(TicketStatuses.InProgress, AuthorId, Operator.Id, TicketAction.Resolve, Author).Outcome,
                Is.EqualTo(TicketDecisionOutcome.NotAssignee));
        });
    }

    [Test]
    public void NewTicketCannotBeResolved()
    {
        var decision = TicketWorkflow.Decide(TicketStatuses.New, AuthorId, null, TicketAction.Resolve, Operator);
        Assert.That(decision.Outcome, Is.EqualTo(TicketDecisionOutcome.InvalidState));
    }

    [TestCase(TicketAction.Reopen, TicketStatuses.InProgress)]
    [TestCase(TicketAction.Close, TicketStatuses.Closed)]
    public void AuthorReopensOrClosesResolvedTicket(TicketAction action, string expected)
    {
        var decision = TicketWorkflow.Decide(TicketStatuses.Resolved, AuthorId, Operator.Id, action, Author);

        Assert.That(decision.IsAllowed, Is.True);
        Assert.That(decision.NewStatus, Is.EqualTo(expected));
        Assert.That(decision.NewAssigneeId, Is.EqualTo(Operator.Id), "The assignee is kept.");
    }

    [TestCase(TicketAction.Reopen)]
    [TestCase(TicketAction.Close)]
    public void OtherUsersCannotSeeAuthorActions(TicketAction action)
    {
        Assert.Multiple(() =>
        {
            Assert.That(TicketWorkflow.Decide(TicketStatuses.Resolved, AuthorId, Operator.Id, action, OtherEmployee).Outcome,
                Is.EqualTo(TicketDecisionOutcome.NotFound));
            Assert.That(TicketWorkflow.Decide(TicketStatuses.Resolved, AuthorId, Operator.Id, action, Operator).Outcome,
                Is.EqualTo(TicketDecisionOutcome.NotFound));
        });
    }

    [TestCase(TicketStatuses.New)]
    [TestCase(TicketStatuses.InProgress)]
    [TestCase(TicketStatuses.Closed)]
    public void OnlyResolvedTicketCanBeReopenedOrClosed(string status)
    {
        Assert.Multiple(() =>
        {
            Assert.That(TicketWorkflow.Decide(status, AuthorId, Operator.Id, TicketAction.Reopen, Author).Outcome,
                Is.EqualTo(TicketDecisionOutcome.InvalidState));
            Assert.That(TicketWorkflow.Decide(status, AuthorId, Operator.Id, TicketAction.Close, Author).Outcome,
                Is.EqualTo(TicketDecisionOutcome.InvalidState));
        });
    }

    [Test]
    public void UnknownActionIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TicketWorkflow.Decide(TicketStatuses.New, AuthorId, null, (TicketAction)42, Operator));
    }

    [Test]
    public void VisibilityAndComments()
    {
        Assert.Multiple(() =>
        {
            Assert.That(TicketWorkflow.CanView(AuthorId, Author), Is.True);
            Assert.That(TicketWorkflow.CanView(AuthorId, Operator), Is.True);
            Assert.That(TicketWorkflow.CanView(AuthorId, OtherEmployee), Is.False);
            Assert.That(TicketWorkflow.CanComment(TicketStatuses.Resolved, AuthorId, Author), Is.True);
            Assert.That(TicketWorkflow.CanComment(TicketStatuses.InProgress, AuthorId, Operator), Is.True);
            Assert.That(TicketWorkflow.CanComment(TicketStatuses.Closed, AuthorId, Author), Is.False);
            Assert.That(TicketWorkflow.CanComment(TicketStatuses.New, AuthorId, OtherEmployee), Is.False);
        });
    }

    [Test]
    public void EveryActionHasDescription()
    {
        foreach (var action in Enum.GetValues<TicketAction>())
        {
            Assert.That(TicketWorkflow.Describe(action), Does.StartWith("Only"));
        }

        Assert.That(TicketWorkflow.Describe((TicketAction)42), Is.Not.Empty);
    }
}
