using AwesomeAssertions;
using Dapper;
using GnuCashUtils.Cli;
using GnuCashUtils.Core;
using GnuCashUtils.Prices;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace GnuCashUtils.Tests.Cli;

/// <summary>
/// End-to-end CLI tests: real argument parsing, MediatR pipeline and SQL against a temp GnuCash file,
/// with only the stock fetcher and config faked.
/// </summary>
public class CliAppTests : IDisposable
{
    private const string Usd = "usd-guid";
    private static readonly DateOnly QuoteDate = new(2026, 12, 22);

    private readonly TestGnuCashDb _db = new();
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();
    private readonly IStockFetcher _fetcher = Substitute.For<IStockFetcher>();
    private AppConfig _config = new();

    public CliAppTests()
    {
        _db.WithCommodity(Usd, "CURRENCY", "USD")
            .WithCommodity("mhcax", "MutualFunds", "MHCAX", "High Yield")
            .WithCommodity("mapax", "MutualFunds", "MAPAX", "WMC Value")
            .WithAccount("acct-mhcax", "mhcax")
            .WithAccount("acct-mapax", "mapax")
            .WithSplit("acct-mhcax", 100_000, 1000)
            .WithSplit("acct-mapax", 50_000, 1000)
            .WithPrice("mhcax", Usd, "2026-12-19 10:59:00", 124, 25);

        _fetcher.GetLatestQuotes(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<StockQuote>>(
            [
                new("MHCAX", QuoteDate, 5.00m),
                new("MAPAX", QuoteDate, 29.69m),
            ]));
    }

    public void Dispose() => _db.Dispose();

    private Task<int> Run(params string[] args)
    {
        var config = Substitute.For<IConfigService>();
        config.CurrentConfig.Returns(_ => _config);
        var cli = new CliApp(_out, _err, services =>
        {
            services.AddSingleton(_fetcher);
            services.AddSingleton(config);
        });
        return cli.Run(args);
    }

    private long PriceCount()
    {
        using var c = _db.Open();
        return c.ExecuteScalar<long>("select count(*) from prices");
    }

    [Fact]
    public async Task PricesUpdateSavesPricesAndPrintsTable()
    {
        var exit = await Run("prices", "update", "--database", _db.Path);

        exit.Should().Be(ExitCodes.Success, _err.ToString());
        PriceCount().Should().Be(3);
        var output = _out.ToString();
        output.Should().MatchRegex(@"MHCAX\s+4\.96\s+2026-12-19\s+5\.00\s+2026-12-22\s+\+0\.81%");
        output.Should().Contain("MAPAX");
        output.Should().Contain("Saved 2 prices.");
    }

    [Fact]
    public async Task DryRunDoesNotWrite()
    {
        var exit = await Run("prices", "update", "--dry-run", "-d", _db.Path);

        exit.Should().Be(ExitCodes.Success);
        PriceCount().Should().Be(1);
        _out.ToString().Should().Contain("Dry run: fetched 2 quotes, nothing saved.");
    }

    [Fact]
    public async Task SecondRunSkipsExistingPrices()
    {
        await Run("prices", "update", "-d", _db.Path);
        _out.GetStringBuilder().Clear();

        var exit = await Run("prices", "update", "-d", _db.Path);

        exit.Should().Be(ExitCodes.Success);
        PriceCount().Should().Be(3);
        _out.ToString().Should().Contain("Saved 0 prices, skipped 2");
    }

    [Fact]
    public async Task QuietPrintsNothingOnSuccess()
    {
        var exit = await Run("prices", "update", "-q", "-d", _db.Path);

        exit.Should().Be(ExitCodes.Success);
        _out.ToString().Should().BeEmpty();
        _err.ToString().Should().BeEmpty();
    }

    [Fact]
    public async Task LockedFileExitsWithLockedCode()
    {
        _db.WithLock();

        var exit = await Run("prices", "update", "-d", _db.Path);

        exit.Should().Be(ExitCodes.FileLocked);
        _err.ToString().Should().Contain("GnuCash has this file open");
        PriceCount().Should().Be(1);
        await _fetcher.DidNotReceive().GetLatestQuotes(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MissingQuoteIsPartialSuccess()
    {
        _fetcher.GetLatestQuotes(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<StockQuote>>([new("MHCAX", QuoteDate, 5.00m)]));

        var exit = await Run("prices", "update", "-q", "-d", _db.Path);

        exit.Should().Be(ExitCodes.PartialSuccess);
        _err.ToString().Should().Contain("No quote for: MAPAX");
        PriceCount().Should().Be(2);
    }

    [Fact]
    public async Task UsesDatabaseFromConfigWhenNotGiven()
    {
        _config = new AppConfig { Database = _db.Path };

        var exit = await Run("prices", "update", "-q");

        exit.Should().Be(ExitCodes.Success, _err.ToString());
        PriceCount().Should().Be(3);
    }

    [Fact]
    public async Task NoDatabaseConfiguredIsAnError()
    {
        var exit = await Run("prices", "update");

        exit.Should().Be(ExitCodes.Error);
        _err.ToString().Should().Contain("No database given");
    }

    [Fact]
    public async Task MissingDatabaseFileIsAnError()
    {
        var exit = await Run("prices", "update", "-d", "/does/not/exist.gnucash");

        exit.Should().Be(ExitCodes.Error);
        _err.ToString().Should().Contain("Database file not found");
    }

    [Fact]
    public async Task RefusesToSaveDummyPricesWithoutFlag()
    {
        var cli = new CliApp(_out, _err, services =>
            services.AddSingleton<IStockFetcher>(new DummyStockFetcher(TimeProvider.System, TimeSpan.Zero)));

        var exit = await cli.Run(["prices", "update", "-d", _db.Path]);

        exit.Should().Be(ExitCodes.Error);
        _err.ToString().Should().Contain("placeholder");
        PriceCount().Should().Be(1);
    }

    [Fact]
    public async Task AccountsCommandStillWorks()
    {
        using (var c = _db.Open())
        {
            c.Execute("insert into accounts values ('root', 'Root Account', 'ROOT', null, 100, 0, null, '', '', 0, 0)");
            c.Execute("update accounts set parent_guid = 'root' where guid like 'acct-%'");
        }

        var exit = await Run("accounts", "-d", _db.Path);

        exit.Should().Be(ExitCodes.Success, _err.ToString());
        _out.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Should().Equal("acct", "acct");
    }

    [Fact]
    public async Task UnknownCommandIsAnError()
    {
        var exit = await Run("nope");

        exit.Should().NotBe(ExitCodes.Success);
    }
}
