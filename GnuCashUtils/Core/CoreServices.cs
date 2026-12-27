using System;
using GnuCashUtils.Core.Behaviors;
using GnuCashUtils.Prices;
using GnuCashUtils.Rules;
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
        services.AddSingleton<IDbConnectionFactory>(sp =>
            new SqliteConnectionFactory(sp.GetRequiredService<IConfigService>().CurrentConfig.Database));
        services.AddSingleton<IConfigService, ConfigService>();
        services.AddSingleton<IRulesService, RulesService>();
        services.AddHttpClient<IStockFetcher, TiingoStockFetcher>(client =>
        {
            client.BaseAddress = TiingoStockFetcher.BaseAddress;
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        return services;
    }
}
