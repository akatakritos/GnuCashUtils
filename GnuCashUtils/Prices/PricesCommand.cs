using System.CommandLine;
using System.Globalization;
using System.Linq;
using System.Text;
using GnuCashUtils.Cli;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace GnuCashUtils.Prices;

/// <summary>
/// <c>GnuCashUtils prices update [--dry-run] [--all]</c>: fetch and save the latest prices without the GUI,
/// meant for cron / launchd.
/// </summary>
public static class PricesCommand
{
    public static Command Build(CliApp cli)
    {
        var dryRun = new Option<bool>("--dry-run", "-n")
        {
            Description = "Fetch quotes and show what would change, but don't write to the database"
        };
        var all = new Option<bool>("--all", "-a")
        {
            Description = "Include commodities with no shares held"
        };
        var quiet = new Option<bool>("--quiet", "-q")
        {
            Description = "Only print problems (handy for cron, which emails any output)"
        };

        var allowDummy = new Option<bool>("--allow-dummy")
        {
            Description = "Allow saving made-up prices from the placeholder fetcher (testing only)",
            Hidden = true
        };

        var update = new Command("update", "Fetch the latest prices and save them to the GnuCash price database")
        {
            dryRun, all, quiet, allowDummy
        };

        update.SetAction(async (parseResult, ct) => await cli.Guard(async () =>
        {
            var services = cli.BuildServices(parseResult);

            // Until a real provider is wired up, don't let a scheduled job fill a real book with fake prices
            if (services.GetRequiredService<IStockFetcher>() is DummyStockFetcher
                && !parseResult.GetValue(dryRun) && !parseResult.GetValue(allowDummy))
                throw new CliException(
                    "The stock fetcher is still the placeholder that makes up prices. " +
                    "Use --dry-run, or --allow-dummy to save them anyway (test files only).");

            var mediator = services.GetRequiredService<IMediator>();
            var result = await mediator.Send(
                new UpdatePrices(IncludeZeroShares: parseResult.GetValue(all), DryRun: parseResult.GetValue(dryRun)), ct);

            if (!parseResult.GetValue(quiet))
                await cli.Out.WriteAsync(Format(result));

            if (result.MissingSymbols.Count > 0)
            {
                await cli.Err.WriteLineAsync($"No quote for: {string.Join(", ", result.MissingSymbols)}");
                return ExitCodes.PartialSuccess;
            }

            return ExitCodes.Success;
        }));

        return new Command("prices", "Work with the GnuCash price database") { update };
    }

    public static string Format(UpdatePricesResult result)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();

        if (result.Updates.Count == 0)
            return "No commodities to update.\n";

        sb.AppendLine($"{"Symbol",-8} {"Last Price",11} {"Last Date",-10}  {"New Price",11} {"Quote Date",-10}  {"Change",8}");
        foreach (var u in result.Updates)
        {
            sb.Append(inv, $"{u.Symbol,-8} {u.OldPrice?.ToString("0.00##", inv),11} {u.OldDate?.ToString("yyyy-MM-dd", inv),-10}  ");
            if (u.NewPrice == null)
                sb.AppendLine($"{"no quote",11}");
            else
                sb.AppendLine(inv,
                    $"{u.NewPrice.Value.ToString("0.00##", inv),11} {u.NewDate?.ToString("yyyy-MM-dd", inv),-10}  {u.Change?.ToString("+0.00%;-0.00%;0.00%", inv),8}");
        }

        sb.AppendLine();
        var found = result.Updates.Count(u => u.NewPrice != null);
        if (result.DryRun)
            sb.AppendLine($"Dry run: fetched {found} quotes, nothing saved.");
        else if (result.Skipped > 0)
            sb.AppendLine($"Saved {result.Inserted} prices, skipped {result.Skipped} that already had a price for that day.");
        else
            sb.AppendLine($"Saved {result.Inserted} prices.");

        return sb.ToString();
    }
}
