using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace IntraNova.Auth;

public static class IntraNovaAuth
{
    public const string Employee = "Employee";
    public const string Operator = "Operator";

    internal const string NameClaim = "name";
    internal const string RoleClaim = "role";

    public static void AddIntraNovaAuthentication(this WebApplicationBuilder builder)
    {
        var issuer = builder.Configuration["Jwt:Issuer"] ?? "IntraNova";
        var audience = builder.Configuration["Jwt:Audience"] ?? "IntraNova.Services";
        var key = builder.Configuration["Jwt:SigningKey"];
        if (string.IsNullOrWhiteSpace(key) || Encoding.UTF8.GetByteCount(key) < 32)
        {
            throw new InvalidOperationException("Set Jwt__SigningKey to a random key of at least 32 UTF-8 bytes.");
        }

        var securityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
        var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);
        builder.Services.AddSingleton(new JwtTokenIssuer(issuer, audience, credentials));

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.IncludeErrorDetails = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = issuer,
                ValidateAudience = true,
                ValidAudience = audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = securityKey,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = NameClaim,
                RoleClaimType = RoleClaim
            };
            options.Events = new JwtBearerEvents
            {
                // Browsers cannot send headers on a WebSocket handshake, so SignalR passes the token in the query string.
                OnMessageReceived = context =>
                {
                    var token = context.Request.Query["access_token"];
                    if (!string.IsNullOrEmpty(token) && context.Request.Path.StartsWithSegments("/hubs"))
                    {
                        context.Token = token;
                    }

                    return Task.CompletedTask;
                },
                OnTokenValidated = context =>
                {
                    if (!Guid.TryParse(context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Sub), out var id)
                        || id == Guid.Empty)
                    {
                        context.Fail("Invalid user identifier.");
                    }

                    return Task.CompletedTask;
                }
            };
        });
        builder.Services.AddAuthorization();

        builder.Services.Configure<SwaggerGenOptions>(options =>
        {
            options.AddSecurityDefinition(JwtBearerDefaults.AuthenticationScheme, new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT"
            });
            options.OperationFilter<BearerOperationFilter>();
        });
    }

    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!);

    public static string GetUserName(this ClaimsPrincipal user) => user.FindFirstValue(NameClaim) ?? string.Empty;

    private sealed class BearerOperationFilter : IOperationFilter
    {
        public BearerOperationFilter()
        {
        }

        public void Apply(OpenApiOperation operation, OperationFilterContext context)
        {
            var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
            if (metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any())
            {
                operation.Security.Add(new OpenApiSecurityRequirement
                {
                    [new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference
                        {
                            Type = ReferenceType.SecurityScheme,
                            Id = JwtBearerDefaults.AuthenticationScheme
                        }
                    }] = Array.Empty<string>()
                });
            }
        }
    }
}
