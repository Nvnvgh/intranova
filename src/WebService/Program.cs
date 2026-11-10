using System.Net;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Shared.Application;
using Shared.Extensions;

namespace WebService;

public static class Program
{
    public static void Main(string[] args)
    {
        var modules = new IConfigurationModule[] { new HttpsModule() };

        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions
            {
                Args = args,
                WebRootPath = Path.Combine(GetSolutionDirectory(), "front/dist"),
            }
        );

        foreach (var module in modules)
            module.ConfigureBuilder(builder);

        WebApplicationDefaults.ConfigureBuilder(builder);

        var app = builder.Build();
        foreach (var module in modules)
            module.ConfigureApplication(app);

        WebApplicationDefaults.ConfigureApplication(app);

        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.MapFallbackToFile("index.html");

        app.Run();
    }

    private static string GetSolutionDirectory()
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory != null && directory.GetFiles("*.sln").Length == 0)
        {
            directory = directory.Parent;
        }
        return directory?.FullName
            ?? throw new DirectoryNotFoundException("Solution directory not found.");
    }

    private interface IConfigurationModule
    {
        void ConfigureBuilder(WebApplicationBuilder builder);
        void ConfigureApplication(WebApplication app);
    }

    private class HttpsModule : IConfigurationModule
    {
        private bool _useHttps = false;

        public void ConfigureBuilder(WebApplicationBuilder builder)
        {
            var isProduction = builder.Environment.IsProduction();
            var domains = builder.Configuration.GetValue<string[]>("Acme:Domains") ?? [];

            _useHttps = isProduction && domains.Length > 0;

            IPAddress? ip = null;
            var rawIp = builder.Configuration.GetValue<string>("Http:Ip");
            if (!string.IsNullOrWhiteSpace(rawIp))
                if (!IPAddress.TryParse(rawIp, out ip))
                    ip = null;

            var httpPort = builder.Configuration.GetValue<int?>("Listen:HttpPort") ?? 80;

            builder.WebHost.ConfigureKestrel(options =>
            {
                options.AddServerHeader = false;
                if (ip is not null)
                    options.Listen(ip, httpPort);
                else if (isProduction)
                    options.ListenAnyIP(httpPort);
                else
                    options.ListenLocalhost(httpPort);
            });

            if (!_useHttps)
                return;

            var httpsPort = builder.Configuration.GetValue<int?>("Listen:HttpsPort") ?? 443;

            void configureListenHttps(ListenOptions options)
            {
                var appServices = options.ApplicationServices;
                options.UseHttps(options =>
                {
                    options.UseLettuceEncrypt(appServices);
                });
            }

            builder.WebHost.ConfigureKestrel(options =>
            {
                if (ip is not null)
                    options.Listen(ip, httpPort, configureListenHttps);
                else
                    options.ListenAnyIP(httpPort, configureListenHttps);
            });

            builder.Services.AddLettuceEncrypt(options =>
            {
                options.DomainNames = domains;
                options.AcceptTermsOfService = true;
                options.EmailAddress = builder.Configuration.GetRequired<string>("Acme:Email");
            });

            builder.Services.AddHttpsRedirection(options =>
            {
                options.HttpsPort = httpsPort;
            });
        }

        public void ConfigureApplication(WebApplication app)
        {
            if (!_useHttps)
                return;

            app.UseHsts();
            app.UseHttpsRedirection();
        }
    }
}
