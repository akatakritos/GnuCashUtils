using System;
using System.CommandLine;
using System.IO;
using System.Threading.Tasks;
using GnuCashUtils.Core;
using GnuCashUtils.Prices;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Events;

namespace GnuCashUtils.Cli;

public static class ExitCodes
{
    public const int Success = 0;
    public const int Error = 1;

    /// <summary>GnuCash has the book open, so nothing was written. Safe to retry later.</summary>
    public const int FileLocked = 2;

    /// <summary>Some commodities had no quote. The rest were saved (or, with --dry-run, would have been).</summary>
    public const int PartialSuccess = 3;
}

/// <summary>
/// Headless entry point: <c>GnuCashUtils &lt;command&gt; [options]</c>. Running with no arguments launches the GUI instead.
/// </summary>
public class CliApp
{
    private readonly TextWriter _out;
    private readonly TextWriter _err;
    private readonly Action<IServiceCollection>? _configureServices;

    // Instance fields, not static: System.CommandLine records each option's parent command, so
    // sharing one Option across RootCommands built by separate Run calls would accumulate parents
    private readonly Option<string?> _databaseOption = new("--database", "-d")
    {
        Description = "Path to the GnuCash sqlite file. Defaults to 'database' in config.yml",
        Recursive = true
    };

    private readonly Option<bool> _verboseOption = new("--verbose", "-v")
    {
        Description = "Show debug logging on stderr",
        Recursive = true
    };

    /// <param name="configureServices">Hook for tests to replace services after the defaults are registered.</param>
    public CliApp(TextWriter? output = null, TextWriter? error = null, Action<IServiceCollection>? configureServices = null)
    {
        _out = output ?? Console.Out;
        _err = error ?? Console.Error;
        _configureServices = configureServices;
    }

    public Task<int> Run(string[] args)
    {
        var root = new RootCommand("GnuCashUtils. Run with no arguments to open the desktop app.")
        {
            _databaseOption,
            _verboseOption,
            BuildAccountsCommand(),
            PricesCommand.Build(this),
        };

        return root.Parse(args).InvokeAsync(new InvocationConfiguration { Output = _out, Error = _err });
    }

    public TextWriter Out => _out;
    public TextWriter Err => _err;

    /// <summary>
    /// Builds the core services and points the connection factory at the database from
    /// <c>--database</c> or config.yml.
    /// </summary>
    public IServiceProvider BuildServices(ParseResult parseResult)
    {
        ConfigureLogging(parseResult.GetValue(_verboseOption));
        Log.Debug("Config dir: {ConfigDir}", ConfigService.ResolveConfigDir());

        var services = new ServiceCollection().AddCoreServices();
        _configureServices?.Invoke(services);
        var provider = services.BuildServiceProvider();

        var database = parseResult.GetValue(_databaseOption);
        if (string.IsNullOrWhiteSpace(database))
            database = provider.GetRequiredService<IConfigService>().CurrentConfig.Database;
        if (string.IsNullOrWhiteSpace(database))
            throw new CliException("No database given. Pass --database or set 'database' in config.yml.");
        if (!File.Exists(database))
            throw new CliException($"Database file not found: {database}");

        provider.GetRequiredService<IDbConnectionFactory>().SetDatabase(database);
        Log.Debug("Using database {Database}", database);
        return provider;
    }

    private void ConfigureLogging(bool verbose)
    {
        // Logs go to stderr so stdout stays clean for the command's output
        Log.Logger = new LoggerConfiguration()
            // Expected failures (file locked, etc.) are reported by Guard, so keep the MediatR timing
            // warnings out of cron mail unless asked for
            .MinimumLevel.Is(verbose ? LogEventLevel.Debug : LogEventLevel.Error)
            .Enrich.FromLogContext()
            .WriteTo.Console(
                outputTemplate: "[{Level:u3}] {Message:lj}{NewLine}{Exception}",
                standardErrorFromLevel: LogEventLevel.Verbose)
            .CreateLogger();
    }

    private Command BuildAccountsCommand()
    {
        var command = new Command("accounts", "List all account full names");
        command.SetAction(async (parseResult, ct) => await Guard(async () =>
        {
            var mediator = BuildServices(parseResult).GetRequiredService<MediatR.IMediator>();
            foreach (var account in await mediator.Send(new FetchAccountsRequest(), ct))
                await _out.WriteLineAsync(account.FullName);
            return ExitCodes.Success;
        }));
        return command;
    }

    /// <summary>
    /// Turns expected failures into a message on stderr and an exit code instead of a stack trace.
    /// </summary>
    public async Task<int> Guard(Func<Task<int>> action)
    {
        try
        {
            return await action();
        }
        catch (GnuCashFileLockedException ex)
        {
            await _err.WriteLineAsync(ex.Message);
            return ExitCodes.FileLocked;
        }
        catch (CliException ex)
        {
            await _err.WriteLineAsync(ex.Message);
            return ExitCodes.Error;
        }
        catch (Exception ex)
        {
            await _err.WriteLineAsync($"Error: {ex.Message}");
            Log.Debug(ex, "Unhandled error");
            return ExitCodes.Error;
        }
        finally
        {
            await Log.CloseAndFlushAsync();
        }
    }
}

public class CliException(string message) : Exception(message);
