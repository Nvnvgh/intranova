using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace IntraNova.Auth;

public sealed class JwtTokenIssuer
{
    private readonly JsonWebTokenHandler _handler = new();
    private readonly string _issuer;
    private readonly string _audience;
    private readonly SigningCredentials _credentials;

    internal JwtTokenIssuer(string issuer, string audience, SigningCredentials credentials)
    {
        _issuer = issuer;
        _audience = audience;
        _credentials = credentials;
    }

    public IssuedToken Issue(Guid userId, string username, string role)
    {
        var issuedAt = DateTimeOffset.UtcNow;
        var expiresAt = issuedAt.AddHours(1);
        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _issuer,
            Audience = _audience,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = _credentials,
            Claims = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                [JwtRegisteredClaimNames.Sub] = userId.ToString(),
                [IntraNovaAuth.NameClaim] = username,
                [IntraNovaAuth.RoleClaim] = role
            }
        });

        return new IssuedToken(token, expiresAt);
    }
}

public sealed record IssuedToken(string AccessToken, DateTimeOffset ExpiresAtUtc);
