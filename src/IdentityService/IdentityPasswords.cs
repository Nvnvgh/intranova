using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using IntraNova.Auth;
using Microsoft.AspNetCore.Identity;

namespace IdentityService;

internal sealed record IdentityAccount(Guid Id, string Username, string Role);

internal sealed class StoredIdentityAccount(IdentityAccount account, string passwordHash)
{
    public IdentityAccount Account { get; } = account;
    public string PasswordHash { get; } = passwordHash;
}

internal sealed class IdentityPasswords
{
    private static readonly IdentityAccount DummyAccount = new(Guid.Empty, "UnknownUser", IntraNovaAuth.Employee);
    private readonly PasswordHasher<IdentityAccount> _hasher = new();
    private readonly string _dummyHash;

    public IdentityPasswords()
    {
        _dummyHash = _hasher.HashPassword(DummyAccount, RandomNumberGenerator.GetHexString(32));
    }

    public StoredIdentityAccount CreateAccount(string username, string password, string role)
    {
        var account = new IdentityAccount(Guid.NewGuid(), username, role);
        return new StoredIdentityAccount(account, _hasher.HashPassword(account, password));
    }

    public bool Verify([NotNullWhen(true)] StoredIdentityAccount? account, string password)
    {
        // Do the same password hashing work for a validly formatted unknown username.
        var result = _hasher.VerifyHashedPassword(
            account?.Account ?? DummyAccount,
            account?.PasswordHash ?? _dummyHash,
            password
        );
        return account is not null && result != PasswordVerificationResult.Failed;
    }
}

internal static class IdentityInput
{
    public static string? CleanUsername(string? input)
    {
        var username = input?.Trim();
        if (username is not { Length: >= 3 and <= 50 })
        {
            return null;
        }

        foreach (var character in username)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('.' or '_' or '-'))
            {
                return null;
            }
        }

        return username;
    }

    public static bool IsValidNewPassword([NotNullWhen(true)] string? password) =>
        password is { Length: >= 12 and <= 128 } && !string.IsNullOrWhiteSpace(password);
}
