using AwesomeAssertions;
using GnuCashUtils.Prices;
using MediatR;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GnuCashUtils.Tests.Prices;

public class UpdatePricesHandlerTests
{
    private readonly Fixture _fixture = new();

    class Fixture
    {
        public const string Usd = "usd-guid";
        public static readonly DateOnly QuoteDate = new(2026, 12, 22);

        public IMediator MockMediator = Substitute.For<IMediator>();

        public List<CommodityPriceInfo> Commodities =
        [
            new("mhcax", "MutualFunds", "MHCAX", "High Yield", 100m, Usd, 4.96m, new DateOnly(2026, 12, 19)),
            new("mapax", "MutualFunds", "MAPAX", "WMC Value", 50m, Usd, 30m, new DateOnly(2026, 12, 19)),
            new("mlabx", "MutualFunds", "MLABX", "Old B Shares", 0m, Usd, 4.54m, new DateOnly(2026, 12, 19)),
        ];

        public List<StockQuote> Quotes =
        [
            new("MHCAX", QuoteDate, 5.00m),
            new("MAPAX", QuoteDate, 29.69m),
            new("MLABX", QuoteDate, 4.60m),
        ];

        public Fixture WithQuotes(params StockQuote[] quotes)
        {
            Quotes = quotes.ToList();
            return this;
        }

        public Fixture WithLockedFile()
        {
            MockMediator.Send(Arg.Any<CheckFileLock>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new GnuCashFileLockedException());
            return this;
        }

        public UpdatePricesHandler BuildSubject()
        {
            MockMediator.Send(Arg.Any<FetchCommodities>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(Commodities));
            MockMediator.Send(Arg.Any<FetchQuotes>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult<IReadOnlyList<StockQuote>>(Quotes));
            MockMediator.Send(Arg.Any<SavePrices>(), Arg.Any<CancellationToken>())
                .Returns(ci => Task.FromResult(new SavePricesResult(ci.Arg<SavePrices>().Prices.Count, 0)));
            return new UpdatePricesHandler(MockMediator);
        }
    }

    [Fact]
    public async Task SavesQuotesForHeldCommodities()
    {
        var result = await _fixture.BuildSubject().Handle(new UpdatePrices(), CancellationToken.None);

        await _fixture.MockMediator.Received(1).Send(
            Arg.Is<SavePrices>(s => s.Prices.SequenceEqual(new[]
            {
                new NewPrice("mhcax", Fixture.Usd, Fixture.QuoteDate, 5.00m),
                new NewPrice("mapax", Fixture.Usd, Fixture.QuoteDate, 29.69m),
            })),
            Arg.Any<CancellationToken>());
        result.Inserted.Should().Be(2);
        result.MissingSymbols.Should().BeEmpty();
    }

    [Fact]
    public async Task OnlyRequestsQuotesForHeldCommodities()
    {
        await _fixture.BuildSubject().Handle(new UpdatePrices(), CancellationToken.None);

        await _fixture.MockMediator.Received(1).Send(
            Arg.Is<FetchQuotes>(q => q.Symbols.SequenceEqual(new[] { "MHCAX", "MAPAX" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task IncludeZeroSharesUpdatesEverything()
    {
        var result = await _fixture.BuildSubject().Handle(new UpdatePrices(IncludeZeroShares: true), CancellationToken.None);

        result.Updates.Select(u => u.Symbol).Should().Equal("MHCAX", "MAPAX", "MLABX");
        result.Inserted.Should().Be(3);
    }

    [Fact]
    public async Task DryRunDoesNotSaveOrCheckLock()
    {
        var result = await _fixture.WithLockedFile().BuildSubject()
            .Handle(new UpdatePrices(DryRun: true), CancellationToken.None);

        await _fixture.MockMediator.DidNotReceive().Send(Arg.Any<SavePrices>(), Arg.Any<CancellationToken>());
        result.DryRun.Should().BeTrue();
        result.Updates.Should().OnlyContain(u => u.NewPrice != null);
    }

    [Fact]
    public async Task LockedFileFailsBeforeFetchingQuotes()
    {
        var handler = _fixture.WithLockedFile().BuildSubject();

        var act = () => handler.Handle(new UpdatePrices(), CancellationToken.None);

        await act.Should().ThrowAsync<GnuCashFileLockedException>();
        await _fixture.MockMediator.DidNotReceive().Send(Arg.Any<FetchQuotes>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MissingQuotesAreReportedAndNotSaved()
    {
        _fixture.WithQuotes(new StockQuote("MHCAX", Fixture.QuoteDate, 5m));

        var result = await _fixture.BuildSubject().Handle(new UpdatePrices(), CancellationToken.None);

        result.MissingSymbols.Should().Equal("MAPAX");
        await _fixture.MockMediator.Received(1).Send(
            Arg.Is<SavePrices>(s => s.Prices.Count == 1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NoQuotesAtAllSkipsSave()
    {
        _fixture.WithQuotes();

        var result = await _fixture.BuildSubject().Handle(new UpdatePrices(), CancellationToken.None);

        await _fixture.MockMediator.DidNotReceive().Send(Arg.Any<SavePrices>(), Arg.Any<CancellationToken>());
        result.MissingSymbols.Should().HaveCount(2);
    }
}
