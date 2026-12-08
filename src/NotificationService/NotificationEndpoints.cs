using System.Security.Claims;
using IntraNova.Auth;
using IntraNova.Notifications;

namespace NotificationService;

internal static class NotificationEndpoints
{
    public static void Map(WebApplication app)
    {
        var group = app.MapGroup("/api/notifications").RequireAuthorization();
        group.MapGet("/", ListAsync).Produces<NotificationFeed>();
        group.MapPost("/{id:guid}/read", MarkReadAsync).Produces(StatusCodes.Status204NoContent);
        group.MapPost("/read-all", MarkAllReadAsync).Produces(StatusCodes.Status204NoContent);
    }

    private static async Task<IResult> ListAsync(ClaimsPrincipal user, NotificationStore store, CancellationToken cancellationToken) =>
        Results.Ok(await store.ListAsync(user.GetUserId(), Role(user), cancellationToken));

    private static async Task<IResult> MarkReadAsync(
        Guid id,
        ClaimsPrincipal user,
        NotificationStore store,
        CancellationToken cancellationToken)
    {
        await store.MarkReadAsync(user.GetUserId(), Role(user), id, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> MarkAllReadAsync(ClaimsPrincipal user, NotificationStore store, CancellationToken cancellationToken)
    {
        await store.MarkReadAsync(user.GetUserId(), Role(user), null, cancellationToken);
        return Results.NoContent();
    }

    private static string Role(ClaimsPrincipal user) =>
        user.IsInRole(IntraNovaAuth.Operator) ? IntraNovaAuth.Operator : IntraNovaAuth.Employee;
}
