using IntraNova.Auth;
using IntraNova.Common.Application;
using Npgsql;

namespace IdentityService;

public static class Program
{
    public static void Main(string[] args)
    {
        BuildApplication(WebApplication.CreateBuilder(args)).Run();
    }

    public static WebApplication BuildApplication(WebApplicationBuilder builder)
    {
        WebApplicationDefaults.ConfigureBuilder(builder);
        builder.AddIntraNovaAuthentication();

        var connectionString = builder.Configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Set ConnectionStrings__Postgres for IdentityService.");
        }

        builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        builder.Services.AddSingleton<IdentityUserStore>();
        builder.Services.AddSingleton<IdentityPasswords>();
        builder.Services.AddHostedService<IdentityDatabaseInitializer>();
        builder.Services.AddHealthChecks().AddCheck<IdentityDatabaseHealthCheck>("identity-postgres", tags: ["ready"]);

        var app = builder.Build();
        WebApplicationDefaults.ConfigureApplication(app, useAuthentication: true);
        IdentityEndpoints.Map(app);
        return app;
    }
}
