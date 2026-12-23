using GnuCashUtils.Core.Behaviors;
using GnuCashUtils.Prices;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace GnuCashUtils.Core;

public static class CoreServices
{
    /// <summary>
    /// Services shared by the desktop app and the headless CLI (no Avalonia / UI dependencies).
    /// </summary>
    public static IServiceCollection AddCoreServices(this IServiceCollection services)
    {
        Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;
        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssemblyContaining<Program>();
            cfg.AddOpenBehavior(typeof(LoggingBehavior<,>));
        });
        services.AddSingleton<IDbConnectionFactory, SqliteConnectionFactory>();
        services.AddSingleton<IConfigService, ConfigService>();
        // TODO: swap for a real provider (Tiingo) once there's an API key in config.yml
        services.AddSingleton<IStockFetcher, DummyStockFetcher>();
        return services;
    }
}
