using System.Security.Claims;
using IntraNova.Auth;
using IntraNova.Common.Application;

namespace IdentityService;

internal static class IdentityEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/auth/register", RegisterAsync).AllowAnonymous().RequireRateLimiting(RateLimitingDefaults.AuthPolicy)
            .Produces<IdentityAccount>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/api/auth/login", LoginAsync).AllowAnonymous().RequireRateLimiting(RateLimitingDefaults.AuthPolicy)
            .Produces<LoginResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
        app.MapGet("/api/users/me", GetCurrentAccountAsync).RequireAuthorization()
            .Produces<IdentityAccount>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        // Operators pick ticket assignees and add colleagues to the support team.
        var operatorsOnly = app.MapGroup("/api/users").RequireAuthorization(policy => policy.RequireRole(IntraNovaAuth.Operator));
        operatorsOnly.MapGet("/", ListAccountsAsync)
            .Produces<IReadOnlyList<IdentityAccount>>()
            .ProducesValidationProblem();
        operatorsOnly.MapGet("/{id:guid}", GetAccountAsync)
            .Produces<IdentityAccount>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        operatorsOnly.MapPost("/operators", CreateOperatorAsync)
            .Produces<IdentityAccount>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> ListAccountsAsync(
        string? role,
        IdentityUserStore users,
        CancellationToken cancellationToken
    )
    {
        if (role is not null && role is not (IntraNovaAuth.Operator or IntraNovaAuth.Employee))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["role"] = ["Use Operator or Employee."],
            });
        }

        return Results.Ok(await users.ListAsync(role, cancellationToken));
    }

    private static async Task<IResult> GetAccountAsync(Guid id, IdentityUserStore users, CancellationToken cancellationToken)
    {
        var account = await users.FindByIdAsync(id, cancellationToken);
        return account is null
            ? Results.Problem("The user was not found.", statusCode: StatusCodes.Status404NotFound)
            : Results.Ok(account);
    }

    private static Task<IResult> CreateOperatorAsync(
        CredentialsRequest? request,
        IdentityUserStore users,
        IdentityPasswords passwords,
        CancellationToken cancellationToken
    ) => CreateAccountAsync(request, IntraNovaAuth.Operator, users, passwords, cancellationToken);

    private static Task<IResult> RegisterAsync(
        CredentialsRequest? request,
        IdentityUserStore users,
        IdentityPasswords passwords,
        CancellationToken cancellationToken
    ) => CreateAccountAsync(request, IntraNovaAuth.Employee, users, passwords, cancellationToken);

    private static async Task<IResult> CreateAccountAsync(
        CredentialsRequest? request,
        string role,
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

        var account = passwords.CreateAccount(username, password, role);
        if (!await users.CreateAccountAsync(account, cancellationToken))
        {
            return Results.Problem("The username is already registered.", statusCode: StatusCodes.Status409Conflict);
        }

        var location = role == IntraNovaAuth.Operator ? $"/api/users/{account.Account.Id:D}" : "/api/users/me";
        return Results.Created(location, account.Account);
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
