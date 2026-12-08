using IntraNova.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Prometheus;

namespace NotificationService.Realtime;

/// <summary>
/// SignalR hub at /hubs/notifications. A connection joins its user's group and, for operators,
/// the operators group; the server pushes "notification" messages, the client only listens.
/// </summary>
[Authorize]
public sealed class NotificationsHub : Hub
{
    public const string Path = "/hubs/notifications";
    public const string NotificationMethod = "notification";

    internal static readonly Gauge Connections = Metrics.CreateGauge(
        "intranova_signalr_connections", "Open SignalR connections to the notifications hub.");

    public override async Task OnConnectedAsync()
    {
        var user = Context.User!;
        await Groups.AddToGroupAsync(Context.ConnectionId, NotificationGroups.ForUser(user.GetUserId()));
        if (user.IsInRole(IntraNovaAuth.Operator))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, NotificationGroups.ForRole(IntraNovaAuth.Operator));
        }

        Connections.Inc();
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        Connections.Dec();
        return base.OnDisconnectedAsync(exception);
    }
}

/// <summary>Maps a notification recipient to the SignalR group that receives it.</summary>
public static class NotificationGroups
{
    public static string ForUser(Guid userId) => $"user:{userId:D}";

    public static string ForRole(string role) => $"role:{role}";

    public static string? For(Guid? recipientId, string? recipientRole) =>
        recipientId is { } id && id != Guid.Empty ? ForUser(id)
        : string.IsNullOrWhiteSpace(recipientRole) ? null
        : ForRole(recipientRole);
}
