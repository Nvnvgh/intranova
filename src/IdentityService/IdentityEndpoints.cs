using System.Security.Claims;
using IntraNova.Auth;

namespace IdentityService;

internal static class IdentityEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/auth/register", RegisterAsync).AllowAnonymous()
            .Produces<IdentityAccount>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/api/auth/login", LoginAsync).AllowAnonymous()
            .Produces<LoginResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
        app.MapGet("/api/users/me", GetCurrentAccountAsync).RequireAuthorization()
            .Produces<IdentityAccount>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
    }

    private static async Task<IResult> RegisterAsync(
        CredentialsRequest? request,
        IdentityUserStore users,
        IdentityPasswords passwords,
        CancellationToken cancellationToken
    )
    {
        var username = IdentityInput.CleanUsername(request?.Username);
        var password = request?.Password;
        if (username is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["username"] = ["Use 3–50 ASCII letters, digits, periods, underscores or hyphens."],
            });
        }

        if (!IdentityInput.IsValidNewPassword(password))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["password"] = ["Use a password of 12–128 characters that is not only whitespace."],
            });
        }

        var account = passwords.CreateAccount(username, password, IntraNovaAuth.Employee);
        if (!await users.CreateAccountAsync(account, cancellationToken))
        {
            return Results.Problem("The username is already registered.", statusCode: StatusCodes.Status409Conflict);
        }

        return Results.Created("/api/users/me", account.Account);
    }

    private static async Task<IResult> LoginAsync(
        CredentialsRequest? request,
        IdentityUserStore users,
        IdentityPasswords passwords,
        JwtTokenIssuer tokenIssuer,
        CancellationToken cancellationToken
    )
    {
        var username = IdentityInput.CleanUsername(request?.Username);
        var password = request?.Password;
        if (username is null || password is not { Length: > 0 and <= 128 })
        {
            return InvalidCredentials();
        }

        var stored = await users.FindByUsernameAsync(username, cancellationToken);
        if (!passwords.Verify(stored, password))
        {
            return InvalidCredentials();
        }

        var account = stored.Account;
        var token = tokenIssuer.Issue(account.Id, account.Username, account.Role);
        return Results.Ok(new LoginResponse(token.AccessToken, token.ExpiresAtUtc, account));
    }

    private static async Task<IResult> GetCurrentAccountAsync(
        ClaimsPrincipal user,
        IdentityUserStore users,
        CancellationToken cancellationToken
    )
    {
        var account = await users.FindByIdAsync(user.GetUserId(), cancellationToken);
        return account is null ? Results.Unauthorized() : Results.Ok(account);
    }

    private static IResult InvalidCredentials() =>
        Results.Problem("Invalid username or password.", statusCode: StatusCodes.Status401Unauthorized);

    private sealed class CredentialsRequest
    {
        public string? Username { get; init; }
        public string? Password { get; init; }
    }

    private sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAtUtc, IdentityAccount User);
}
