using IntraNova.Common.Application;

namespace SupportService;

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
