using IntraNova.Common.Application;

namespace NotificationService;

public static class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        WebApplicationDefaults.ConfigureBuilder(builder);

        var app = builder.Build();
        WebApplicationDefaults.ConfigureApplication(app);

        app.Run();
    }
}
