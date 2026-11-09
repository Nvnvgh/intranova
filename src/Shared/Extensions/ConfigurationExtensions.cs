namespace Shared.Extensions;

public static class ConfigurationExtensions
{
    public static T GetRequired<T>(this IConfiguration config, string key) =>
        config.GetValue<T>(key)
        ?? throw new InvalidOperationException(
            $"Configuration value '{key}' is required but was not set."
        );
}
