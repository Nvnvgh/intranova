using IntraNova.Messaging;

namespace NotificationService;

/// <summary>A notification for one user (RecipientId) or for everyone with a role (RecipientRole).</summary>
public sealed record NotificationDraft(Guid? RecipientId, string? RecipientRole, string Kind, Guid TicketId, string Message);

/// <summary>Decides who is told about each ticket event. Pure, so the rules are unit-tested.</summary>
public static class NotificationRouter
{
    public const string OperatorRole = "Operator";

    public static IReadOnlyList<NotificationDraft> Route(TicketCreated message) =>
    [
        new(null, OperatorRole, "TicketCreated", message.TicketId,
            $"Новая заявка «{message.Title}», приоритет {DescribePriority(message.Priority)}")
    ];

    public static IReadOnlyList<NotificationDraft> Route(TicketStatusChanged message)
    {
        var drafts = new List<NotificationDraft>();
        void Notify(Guid? recipient, string text)
        {
            if (recipient is { } id && id != Guid.Empty && id != message.ChangedBy && drafts.TrueForAll(d => d.RecipientId != id))
            {
                drafts.Add(new NotificationDraft(id, null, $"Ticket{message.Action}", message.TicketId, text));
            }
        }

        switch (message.Action)
        {
            case "Take":
                Notify(message.AuthorId, $"Заявка «{message.Title}» взята в работу");
                break;
            case "Assign":
                Notify(message.AssigneeId, $"Вам назначена заявка «{message.Title}»");
                Notify(message.AuthorId, $"По заявке «{message.Title}» назначен исполнитель");
                break;
            case "Resolve":
                Notify(message.AuthorId, $"Заявка «{message.Title}» решена. Подтвердите решение или переоткройте её");
                break;
            case "Reopen":
                Notify(message.AssigneeId, $"Автор переоткрыл заявку «{message.Title}»");
                break;
            case "Close":
                Notify(message.AssigneeId, $"Автор подтвердил решение и закрыл заявку «{message.Title}»");
                break;
        }

        return drafts;
    }

    public static IReadOnlyList<NotificationDraft> Route(TicketOverdue message)
    {
        var text = $"Истёк срок решения заявки «{message.Title}»";
        return message.AssigneeId is { } assignee && assignee != Guid.Empty
            ? [new NotificationDraft(assignee, null, "TicketOverdue", message.TicketId, text)]
            : [new NotificationDraft(null, OperatorRole, "TicketOverdue", message.TicketId, text)];
    }

    public static string DescribePriority(string priority) => priority switch
    {
        "Low" => "низкий",
        "High" => "высокий",
        "Critical" => "критический",
        _ => "обычный"
    };
}
