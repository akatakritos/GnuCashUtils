using Avalonia;
using System;
using System.IO;
using GnuCashUtils.BulkEdit;
using GnuCashUtils.Categorization;
using GnuCashUtils.Cli;
using GnuCashUtils.Core;
using GnuCashUtils.Core.Toasts;
using GnuCashUtils.Nyl;
using GnuCashUtils.Prices;
using GnuCashUtils.Reporting;
using GnuCashUtils.Reporting.CashFlowReport;
using GnuCashUtils.Reporting.ExpensesReport;
using GnuCashUtils.Reporting.InvestmentReport;
using GnuCashUtils.Reporting.TransactionReport;
using GnuCashUtils.Reporting.ValueOverTime;
using GnuCashUtils.Rules;
using GnuCashUtils.Tagger;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
using Serilog;
using Splat.Microsoft.Extensions.DependencyInjection;
using Splat;
using Splat.Serilog;
using TransactionReportViewModel = GnuCashUtils.Reporting.TransactionReport.TransactionReportViewModel;

namespace GnuCashUtils;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static int Main(string[] args)
    {
        // Any arguments means headless CLI mode (e.g. `GnuCashUtils prices update` from cron).
        // Older macOS passes -psn_* when launching from Finder; that should still open the GUI.
        if (args.Length > 0 && !args[0].StartsWith("-psn"))
            return new CliApp().Run(args).GetAwaiter().GetResult();

        Log.Logger = new LoggerConfiguration()
            .Enrich.FromLogContext()
            .MinimumLevel.Debug()
            .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Information)
            // .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command",
            //     Serilog.Events.LogEventLevel.Warning)
            .WriteTo.Console(
                outputTemplate:
                "[{Timestamp:yyyy-MM-dd HH:mm:ss.ff} {SourceContext,-48} {Level:u3}] {Message:lj}{NewLine}{Exception}")
            .WriteTo.File(
                Path.Combine(ConfigService.ResolveConfigDir(), "logs", "gnucashutils-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                shared: true,
                outputTemplate:
                "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff} {SourceContext,-48} {Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        Log.Information("Starting GnuCashUtils. Config dir: {ConfigDir} (override {EnvVar}={EnvValue})",
            ConfigService.ResolveConfigDir(), ConfigService.ConfigDirEnvVar,
            Environment.GetEnvironmentVariable(ConfigService.ConfigDirEnvVar) ?? "<unset>");

        var app = BuildAvaloniaApp();
        try
        {
            RegisterUiServices();
        }
        catch (InvalidConfigException ex)
        {
            // Nothing to show a window for yet: say what's wrong in the log and on stderr, then stop
            Log.Fatal("{Message}", ex.Message);
            Console.Error.WriteLine(ex.Message);
            Log.CloseAndFlush();
            return 1;
        }

        return app.StartWithClassicDesktopLifetime(args);
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace()
            .UseReactiveUI(_ => { });

    private static void RegisterUiServices()
    {
        var services = new ServiceCollection();
        services.AddCoreServices();
        services.AddTransient<IViewFor<BulkEditScreenViewModel>, BulkEditScreen>();
        services.AddTransient<BulkEditScreenViewModel>();

        services.AddTransient<IViewFor<CategorizationScreenViewModel>, CategorizationScreen>();
        services.AddTransient<CategorizationScreenViewModel>();
        
        services.AddTransient<IViewFor<NylScreenViewModel>, NylScreen>();
        services.AddTransient<NylScreenViewModel>();

        services.AddTransient<IViewFor<TaggerScreenViewModel>, TaggerScreen>();
        services.AddTransient<TaggerScreenViewModel>();

        services.AddTransient<ReportingScreenViewModel>();
        services.AddTransient<IViewFor<ReportingScreenViewModel>, ReportingScreen>();
        services.AddTransient<IViewFor<PricesScreenViewModel>, PricesScreen>();
        services.AddTransient<PricesScreenViewModel>();

        services.AddTransient<IReport, TransactionReportViewModel>();
        services.AddTransient<IViewFor<TransactionReportViewModel>, TransactionReport>();
        services.AddTransient<IReport, InvestmentReportViewModel>();
        services.AddTransient<IViewFor<InvestmentReportViewModel>, InvestmentReportView>();
        services.AddTransient<IReport, ValueOverTimeViewModel>();
        services.AddTransient<IViewFor<ValueOverTimeViewModel>, ValueOverTimeView>();
        services.AddTransient<IReport, ExpensesReportViewModel>();
        services.AddTransient<IViewFor<ExpensesReportViewModel>, ExpensesReportView>();
        services.AddTransient<IReport, CashFlowReportViewModel>();
        services.AddTransient<IViewFor<CashFlowReportViewModel>, CashFlowReportView>();
        
        services.AddTransient<IViewFor<RulesScreenViewModel>, RulesScreen>();
        services.AddTransient<RulesScreenViewModel>();

        services.AddSingleton<IToastService, ToastService>();
        services.AddSingleton<IAccountStore, AccountStore>();
        services.AddTransient<IClassifierBuilder, ClassifierBuilder>();
        services.UseMicrosoftDependencyResolver();
        Locator.CurrentMutable.UseSerilogFullLogger();

        // Fail at startup, not on the first query or the first CSV, when config.yml is wrong
        var config = Locator.Current.GetRequiredService<IConfigService>().CurrentConfig;
        ConfigValidator.EnsureValid(config);
        Log.Information("Using database {Database}", config.Database);
        if (ConfigValidator.TiingoKeyProblem(config) is { } tiingoProblem)
            Log.Warning("Fetching quotes is disabled: {Reason}", tiingoProblem);
    }
}
