using IntraNova.Auth;
using Npgsql;

namespace IdentityService;

internal sealed class IdentityUserStore(NpgsqlDataSource dataSource)
{
    private const string InsertAccountSql = """
        INSERT INTO intranova_identity.users (id, username, normalized_username, role, password_hash)
        VALUES (@id, @username, @normalized_username, @role, @password_hash)
        ON CONFLICT (normalized_username) DO NOTHING
        """;

    public async Task InitializeAsync(StoredIdentityAccount? bootstrapOperator, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // All replicas serialize the initial schema and operator creation in one transaction.
        await using (var command = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtext('intranova_identity_schema'))",
            connection,
            transaction
        ))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = new NpgsqlCommand("""
            CREATE SCHEMA IF NOT EXISTS intranova_identity;
            CREATE TABLE IF NOT EXISTS intranova_identity.users (
                id uuid PRIMARY KEY,
                username varchar(50) NOT NULL,
                normalized_username varchar(50) NOT NULL UNIQUE,
                role text NOT NULL CHECK (role IN ('Employee', 'Operator')),
                password_hash text NOT NULL,
                created_at_utc timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP
            );
            """, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        if (bootstrapOperator is not null)
        {
            await using var insert = new NpgsqlCommand(InsertAccountSql, connection, transaction);
            if (!await InsertAccountAsync(insert, bootstrapOperator, cancellationToken))
            {
                await using var findRole = new NpgsqlCommand("""
                    SELECT role FROM intranova_identity.users WHERE normalized_username = @normalized_username
                    """, connection, transaction);
                findRole.Parameters.AddWithValue("normalized_username", Normalize(bootstrapOperator.Account.Username));
                var role = await findRole.ExecuteScalarAsync(cancellationToken) as string;
                if (!string.Equals(role, IntraNovaAuth.Operator, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "The configured bootstrap operator username already belongs to a non-operator account."
                    );
                }
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> CreateAccountAsync(StoredIdentityAccount account, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(InsertAccountSql);
        return await InsertAccountAsync(command, account, cancellationToken);
    }

    public async Task<StoredIdentityAccount?> FindByUsernameAsync(string username, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id, username, role, password_hash
            FROM intranova_identity.users
            WHERE normalized_username = @normalized_username
            """);
        command.Parameters.AddWithValue("normalized_username", Normalize(username));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new StoredIdentityAccount(ReadAccount(reader), reader.GetString(3))
            : null;
    }

    public async Task<IdentityAccount?> FindByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id, username, role FROM intranova_identity.users WHERE id = @id
            """);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadAccount(reader) : null;
    }

    public async Task<IReadOnlyList<IdentityAccount>> ListAsync(string? role, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id, username, role FROM intranova_identity.users
            WHERE @role IS NULL OR role = @role
            ORDER BY normalized_username
            LIMIT 500
            """);
        command.Parameters.AddWithValue("role", NpgsqlTypes.NpgsqlDbType.Text, (object?)role ?? DBNull.Value);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var accounts = new List<IdentityAccount>();
        while (await reader.ReadAsync(cancellationToken))
        {
            accounts.Add(ReadAccount(reader));
        }

        return accounts;
    }

    private static async Task<bool> InsertAccountAsync(
        NpgsqlCommand command,
        StoredIdentityAccount account,
        CancellationToken cancellationToken
    )
    {
        command.Parameters.AddWithValue("id", account.Account.Id);
        command.Parameters.AddWithValue("username", account.Account.Username);
        command.Parameters.AddWithValue("normalized_username", Normalize(account.Account.Username));
        command.Parameters.AddWithValue("role", account.Account.Role);
        command.Parameters.AddWithValue("password_hash", account.PasswordHash);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private static IdentityAccount ReadAccount(NpgsqlDataReader reader) =>
        new(reader.GetGuid(0), reader.GetString(1), reader.GetString(2));

    private static string Normalize(string username) => username.ToUpperInvariant();
}
