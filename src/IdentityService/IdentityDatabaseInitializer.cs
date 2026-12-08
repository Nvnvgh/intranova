using IntraNova.Auth;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace IdentityService;

internal sealed class IdentityDatabaseInitializer(
    IdentityUserStore users,
    IdentityPasswords passwords,
    IConfiguration configuration
) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var rawUsername = configuration["BootstrapOperator:Username"];
        var password = configuration["BootstrapOperator:Password"];
        if (rawUsername is null && password is null)
        {
            return users.InitializeAsync(null, cancellationToken);
        }

        var username = IdentityInput.CleanUsername(rawUsername);
        if (username is null || !IdentityInput.IsValidNewPassword(password))
        {
            throw new InvalidOperationException(
                "Set both BootstrapOperator__Username (3–50 letters, digits, periods, underscores or hyphens) " +
                "and BootstrapOperator__Password (12–128 characters), or leave both unset."
            );
        }

        var bootstrapOperator = passwords.CreateAccount(username, password, IntraNovaAuth.Operator);
        return users.InitializeAsync(bootstrapOperator, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

internal sealed class IdentityDatabaseHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            await using var command = dataSource.CreateCommand("SELECT 1 FROM intranova_identity.users LIMIT 0");
            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (NpgsqlException)
        {
            return HealthCheckResult.Unhealthy("The IdentityService database is unavailable.");
        }
    }
}
