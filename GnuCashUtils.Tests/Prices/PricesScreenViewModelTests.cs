using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using System.Reactive.Subjects;
using AwesomeAssertions;
using GnuCashUtils.Core;
using GnuCashUtils.Prices;
using MediatR;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using ReactiveUI;

namespace GnuCashUtils.Tests.Prices;

public class PricesScreenViewModelTests
{
    private readonly Fixture _fixture = new();

    class Fixture
    {
        public const string Usd = "usd-guid";
        public static readonly DateOnly QuoteDate = new(2026, 12, 22);

        public IMediator MockMediator = Substitute.For<IMediator>();
        public IDbConnectionFactory MockDbFactory = Substitute.For<IDbConnectionFactory>();
        public Subject<string> DatabaseChanged = new();

        public static List<CommodityPriceInfo> SampleCommodities() =>
        [
            new("mhcax", "MutualFunds", "MHCAX", "High Yield Corp Bond A", 36236.249m, Usd, 4.96m, new DateOnly(2026, 12, 19)),
            new("mapax", "MutualFunds", "MAPAX", "WMC Value Fund A", 2146.325m, Usd, 30m, new DateOnly(2026, 12, 19)),
            new("mlabx", "MutualFunds", "MLABX", "Winslow Large Cap Growth B", 0m, Usd, 4.54m, new DateOnly(2026, 12, 19)),
        ];

        public List<CommodityPriceInfo> Commodities = SampleCommodities();

        public List<StockQuote> Quotes =
        [
            new("MHCAX", QuoteDate, 5.00m),
            new("MAPAX", QuoteDate, 29.69m),
            new("MLABX", QuoteDate, 4.60m),
        ];

        public SavePricesResult SaveResult = new(2, 0);

        public Fixture WithQuotes(params StockQuote[] quotes)
        {
            Quotes = quotes.ToList();
            return this;
        }

        public Fixture WithSaveResult(SavePricesResult result)
        {
            SaveResult = result;
            return this;
        }

        // Unlike the CLAUDE.md pattern this doesn't Activate(): LoadCommand is executed explicitly so
        // tests control when loading happens, and the activation tests activate themselves.
        public PricesScreenViewModel BuildSubject()
        {
            RxSchedulers.MainThreadScheduler = ImmediateScheduler.Instance;
            MockDbFactory.DatabaseChanged.Returns(DatabaseChanged);

            MockMediator.Send(Arg.Any<FetchCommodities>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(Commodities));
            MockMediator.Send(Arg.Any<FetchQuotes>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult<IReadOnlyList<StockQuote>>(Quotes));
            MockMediator.Send(Arg.Any<SavePrices>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(SaveResult));

            return new PricesScreenViewModel(MockMediator, MockDbFactory);
        }
    }

    private async Task<PricesScreenViewModel> BuildAndLoad()
    {
        var vm = _fixture.BuildSubject();
        await vm.LoadCommand.Execute().ToTask();
        return vm;
    }

    private async Task<PricesScreenViewModel> BuildLoadAndFetch()
    {
        var vm = await BuildAndLoad();
        await vm.FetchCommand.Execute().ToTask();
        return vm;
    }

    [Fact]
    public async Task ActivatingLoadsCommodities()
    {
        var vm = _fixture.BuildSubject();

        vm.Activator.Activate();
        await vm.LoadCommand.IsExecuting.Where(x => !x).FirstAsync().ToTask();

        await _fixture.MockMediator.Received(1).Send(Arg.Any<FetchCommodities>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReactivatingDoesNotReloadAndLoseFetchedPrices()
    {
        var vm = await BuildLoadAndFetch();
        vm.Activator.Activate().Dispose();

        vm.Activator.Activate();

        await _fixture.MockMediator.Received(1).Send(Arg.Any<FetchCommodities>(), Arg.Any<CancellationToken>());
        vm.Rows.Should().OnlyContain(r => r.NewPrice != null);
    }

    [Fact]
    public async Task HidesCommoditiesWithNoSharesByDefault()
    {
        var vm = await BuildAndLoad();

        vm.Rows.Select(r => r.Symbol).Should().Equal("MAPAX", "MHCAX");
    }

    [Fact]
    public async Task ShowAllCommoditiesIncludesZeroShareRows()
    {
        var vm = await BuildAndLoad();

        vm.ShowAllCommodities = true;

        vm.Rows.Select(r => r.Symbol).Should().Equal("MAPAX", "MHCAX", "MLABX");
    }

    [Fact]
    public async Task FetchOnlyRequestsVisibleSymbols()
    {
        await BuildLoadAndFetch();

        await _fixture.MockMediator.Received(1).Send(
            Arg.Is<FetchQuotes>(q => q.Symbols.OrderBy(s => s).SequenceEqual(new[] { "MAPAX", "MHCAX" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FetchFillsNewPricesAndChecksThem()
    {
        var vm = await BuildLoadAndFetch();

        var mhcax = vm.Rows.Single(r => r.Symbol == "MHCAX");
        mhcax.NewPrice.Should().Be(5.00m);
        mhcax.NewPriceDate.Should().Be(Fixture.QuoteDate);
        mhcax.Include.Should().BeTrue();
        vm.PendingCount.Should().Be(2);
    }

    [Fact]
    public async Task FetchMatchesSymbolsCaseInsensitively()
    {
        _fixture.WithQuotes(new StockQuote("mhcax", Fixture.QuoteDate, 5m), new StockQuote("mapax", Fixture.QuoteDate, 29m));

        var vm = await BuildLoadAndFetch();

        vm.Rows.Should().OnlyContain(r => r.NewPrice != null);
    }

    [Fact]
    public async Task MissingQuoteIsFlaggedAndNotIncluded()
    {
        _fixture.WithQuotes(new StockQuote("MHCAX", Fixture.QuoteDate, 5m));

        var vm = await BuildLoadAndFetch();

        var mapax = vm.Rows.Single(r => r.Symbol == "MAPAX");
        mapax.FetchError.Should().Be("No quote");
        mapax.Include.Should().BeFalse();
        vm.PendingCount.Should().Be(1);
        vm.StatusMessage.Should().Contain("no quote for MAPAX");
    }

    [Fact]
    public async Task ZeroPriceQuoteIsTreatedAsMissing()
    {
        _fixture.WithQuotes(new StockQuote("MHCAX", Fixture.QuoteDate, 5m), new StockQuote("MAPAX", Fixture.QuoteDate, 0m));

        var vm = await BuildLoadAndFetch();

        vm.Rows.Single(r => r.Symbol == "MAPAX").FetchError.Should().Be("No quote");
    }

    [Fact]
    public async Task UncheckingARowReducesPendingCount()
    {
        var vm = await BuildLoadAndFetch();

        vm.Rows.Single(r => r.Symbol == "MAPAX").Include = false;

        vm.PendingCount.Should().Be(1);
    }

    [Fact]
    public async Task SaveCannotExecuteBeforeFetching()
    {
        var vm = await BuildAndLoad();

        var canSave = await vm.SaveCommand.CanExecute.FirstAsync();

        canSave.Should().BeFalse();
    }

    [Fact]
    public async Task SaveSendsOnlyCheckedRows()
    {
        var vm = await BuildLoadAndFetch();
        vm.Rows.Single(r => r.Symbol == "MAPAX").Include = false;

        await vm.SaveCommand.Execute().ToTask();

        await _fixture.MockMediator.Received(1).Send(
            Arg.Is<SavePrices>(s => s.Prices.Count == 1 &&
                                    s.Prices[0] == new NewPrice("mhcax", Fixture.Usd, Fixture.QuoteDate, 5.00m)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveReloadsAndReportsResult()
    {
        _fixture.WithSaveResult(new SavePricesResult(1, 1));
        var vm = await BuildLoadAndFetch();

        await vm.SaveCommand.Execute().ToTask();
        await vm.LoadCommand.IsExecuting.Where(x => !x).FirstAsync().ToTask();

        await _fixture.MockMediator.Received(2).Send(Arg.Any<FetchCommodities>(), Arg.Any<CancellationToken>());
        vm.StatusMessage.Should().Be("Saved 1 prices, skipped 1 that already had a price for that day");
        vm.IsError.Should().BeFalse();
    }

    [Fact]
    public async Task SaveErrorIsShownInStatus()
    {
        var vm = await BuildLoadAndFetch();
        _fixture.MockMediator.Send(Arg.Any<SavePrices>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GnuCashFileLockedException());

        await vm.SaveCommand.Execute().Catch(Observable.Empty<SaveOutcome>()).DefaultIfEmpty().ToTask();

        vm.IsError.Should().BeTrue();
        vm.StatusMessage.Should().Contain("GnuCash has this file open");
    }

    [Fact]
    public async Task DeactivatingDuringFirstLoadDoesNotCancelIt()
    {
        var pending = new TaskCompletionSource<List<CommodityPriceInfo>>();
        var vm = _fixture.BuildSubject();
        // Honor the token like a real handler would, so cancellation is observable
        _fixture.MockMediator.Send(Arg.Any<FetchCommodities>(), Arg.Any<CancellationToken>())
            .Returns(ci => pending.Task.WaitAsync(ci.Arg<CancellationToken>()));

        var activation = vm.Activator.Activate();
        activation.Dispose(); // user switched to another screen mid-load
        pending.SetResult(Fixture.SampleCommodities());
        await vm.LoadCommand.IsExecuting.Where(x => !x).FirstAsync().ToTask();

        vm.Rows.Should().HaveCount(2);
    }

    [Fact]
    public async Task OpeningADifferentBookReloadsAndDiscardsFetchedPrices()
    {
        var vm = await BuildLoadAndFetch();
        _fixture.Commodities = [new("other", "MutualFunds", "OTHER", "Other Book Fund", 1m, "usd-2", 10m, null)];

        _fixture.DatabaseChanged.OnNext("/other.gnucash");
        await vm.LoadCommand.IsExecuting.Where(x => !x).FirstAsync().ToTask();

        vm.Rows.Select(r => r.Symbol).Should().Equal("OTHER");
        vm.PendingCount.Should().Be(0);
    }

    [Fact]
    public async Task OpeningADifferentBookWhileBusyReloadsWhenIdle()
    {
        var vm = await BuildAndLoad();
        var fetch = new TaskCompletionSource<IReadOnlyList<StockQuote>>();
        _fixture.MockMediator.Send(Arg.Any<FetchQuotes>(), Arg.Any<CancellationToken>()).Returns(_ => fetch.Task);
        _fixture.Commodities = [new("other", "MutualFunds", "OTHER", "Other Book Fund", 1m, "usd-2", 10m, null)];

        vm.FetchCommand.Execute().Subscribe(_ => { }, _ => { });
        _fixture.DatabaseChanged.OnNext("/other.gnucash");
        fetch.SetResult(_fixture.Quotes);
        // IsBusy briefly goes false between the fetch ending and the reload starting, so wait on the reload itself
        await vm.WhenAnyValue(x => x.StatusMessage).Where(s => s.StartsWith("Loaded"))
            .FirstAsync().Timeout(TimeSpan.FromSeconds(2)).ToTask();

        vm.Rows.Select(r => r.Symbol).Should().Equal("OTHER");
        vm.Rows.Should().OnlyContain(r => r.NewPrice == null);
    }

    [Fact]
    public async Task NothingCanExecuteWhileSaving()
    {
        var vm = await BuildLoadAndFetch();
        var save = new TaskCompletionSource<SavePricesResult>();
        _fixture.MockMediator.Send(Arg.Any<SavePrices>(), Arg.Any<CancellationToken>()).Returns(_ => save.Task);

        vm.SaveCommand.Execute().Subscribe(_ => { }, _ => { });

        (await vm.FetchCommand.CanExecute.FirstAsync()).Should().BeFalse();
        (await vm.LoadCommand.CanExecute.FirstAsync()).Should().BeFalse();
        save.SetResult(new SavePricesResult(2, 0));
    }

    [Fact]
    public async Task NothingCanExecuteWhileFetching()
    {
        var vm = await BuildAndLoad();
        var fetch = new TaskCompletionSource<IReadOnlyList<StockQuote>>();
        _fixture.MockMediator.Send(Arg.Any<FetchQuotes>(), Arg.Any<CancellationToken>()).Returns(_ => fetch.Task);

        vm.FetchCommand.Execute().Subscribe(_ => { }, _ => { });

        (await vm.LoadCommand.CanExecute.FirstAsync()).Should().BeFalse();
        fetch.SetResult(_fixture.Quotes);
    }

    [Fact]
    public async Task SaveStaysBusyUntilReloadFinishes()
    {
        var vm = await BuildLoadAndFetch();
        var reload = new TaskCompletionSource<List<CommodityPriceInfo>>();
        _fixture.MockMediator.Send(Arg.Any<FetchCommodities>(), Arg.Any<CancellationToken>()).Returns(_ => reload.Task);

        vm.SaveCommand.Execute().Subscribe(_ => { }, _ => { });
        await Task.Delay(20); // let SavePrices complete on the thread pool

        vm.IsBusy.Should().BeTrue();
        (await vm.SaveCommand.CanExecute.FirstAsync()).Should().BeFalse();

        reload.SetResult(Fixture.SampleCommodities());
        await vm.WhenAnyValue(x => x.IsBusy).Where(b => !b).FirstAsync().ToTask();
        vm.StatusMessage.Should().StartWith("Saved 2 prices");
    }

    [Fact]
    public void SettingNewPriceDateRaisesIsPending()
    {
        var row = PriceRow.FromInfo(Fixture.SampleCommodities()[0]);
        row.NewPrice = 5m;
        row.Include = true;
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        row.NewPriceDate = Fixture.QuoteDate;

        changed.Should().Contain(nameof(PriceRow.IsPending));
        row.IsPending.Should().BeTrue();
    }

    [Fact]
    public void ChangeIsComputedFromLastPrice()
    {
        var row = PriceRow.FromInfo(Fixture.SampleCommodities()[0]);

        row.NewPrice = 5.208m; // 4.96 * 1.05

        row.Change.Should().Be(0.05m);
    }

    [Fact]
    public void MarketValueUsesNewPriceWhenAvailable()
    {
        var row = PriceRow.FromInfo(Fixture.SampleCommodities()[1]); // 2146.325 shares @ 30

        row.MarketValue.Should().Be(64389.75m);
        row.NewPrice = 29.69m;
        row.MarketValue.Should().Be(2146.325m * 29.69m);
    }

    [Fact]
    public void ChangingNewPriceRaisesDerivedPropertyChanges()
    {
        var row = PriceRow.FromInfo(Fixture.SampleCommodities()[0]);
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        row.NewPrice = 5m;

        changed.Should().Contain([nameof(PriceRow.Change), nameof(PriceRow.MarketValue), nameof(PriceRow.IsPending)]);
    }
}
