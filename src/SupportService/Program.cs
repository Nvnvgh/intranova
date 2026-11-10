using IntraNova.Common.Application;
using IntraNova.Messaging;

namespace SupportService;

public static class Program
{
    public static void Main(string[] args)
    {
        BuildApplication(WebApplication.CreateBuilder(args)).Run();
    }

    public static WebApplication BuildApplication(WebApplicationBuilder builder)
    {
        WebApplicationDefaults.ConfigureBuilder(builder);
        // A publisher without consumers needs the bus endpoint to track broker availability.
        builder.Services.AddRabbitMqMessaging(builder.Configuration, startBusEndpoint: true);

        var app = builder.Build();
        WebApplicationDefaults.ConfigureApplication(app);

        return app;
    }
}
