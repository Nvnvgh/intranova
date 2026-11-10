using IntraNova.Common.Application;
using IntraNova.Messaging;
using MassTransit;
using NotificationService.Consumers;

namespace NotificationService;

public static class Program
{
    public static void Main(string[] args)
    {
        BuildApplication(WebApplication.CreateBuilder(args)).Run();
    }

    public static WebApplication BuildApplication(WebApplicationBuilder builder)
    {
        WebApplicationDefaults.ConfigureBuilder(builder);
        builder.Services.AddRabbitMqMessaging(builder.Configuration, bus =>
        {
            bus.AddConsumer<TicketCreatedConsumer>()
                .Endpoint(endpoint => endpoint.Name = "notification-ticket-created");
        });

        var app = builder.Build();
        WebApplicationDefaults.ConfigureApplication(app);

        return app;
    }
}
