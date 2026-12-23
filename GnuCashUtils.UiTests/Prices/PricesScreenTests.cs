using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using AwesomeAssertions;
using GnuCashUtils.Core;
using GnuCashUtils.Core.Controls;
using GnuCashUtils.Prices;
using MediatR;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit.Abstractions;

namespace GnuCashUtils.UiTests.Prices;

public class PricesScreenTests(ITestOutputHelper output)
{
    private const string Usd = "usd-guid";
    private static readonly DateOnly LastDate = new(2026, 12, 19);
    private static readonly DateOnly QuoteDate = new(2026, 12, 22);

    private readonly IMediator _mediator = Substitute.For<IMediator>();
    private readonly IDbConnectionFactory _dbFactory = Substitute.For<IDbConnectionFactory>();
    private readonly System.Reactive.Subjects.Subject<string> _databaseChanged = new();

    private static List<CommodityPriceInfo> Commodities() =>
    [
        new("mapax", "MutualFunds", "MAPAX", "MainStay WMC Value Fund Class A", 2146.325m, Usd, 29.50m, LastDate),
        new("mcoax", "MutualFunds", "MCOAX", "MainStay MacKay Convertible Fund A", 1772.481m, Usd, 18.33m, LastDate),
        new("mhcax", "MutualFunds", "MHCAX", "MainStay MacKay High Yield Corp Bond A", 36236.249m, Usd, 4.96m, LastDate),
        new("mlaax", "MutualFunds", "MLAAX", "MainStay Winslow Large Cap Growth Cl A", 19505.696m, Usd, 7.25m, LastDate),
        new("mlabx", "MutualFunds", "MLABX", "NYLI Winslow Large Cap Growth B", 0m, Usd, 4.54m, LastDate),
        new("msxax", "MutualFunds", "MSXAX", "MainStay S&P 500 Index Fund Class A", 1622.892m, Usd, 77.15m, LastDate),
    ];

    private static List<StockQuote> Quotes() =>
    [
        new("MAPAX", QuoteDate, 29.69m),
        new("MCOAX", QuoteDate, 18.33m),
        new("MHCAX", QuoteDate, 4.97m),
        new("MLAAX", QuoteDate, 7.18m),
        // MSXAX intentionally missing to show the "No quote" state
    ];

    private (Window Window, PricesScreen Screen, PricesScreenViewModel Vm) BuildScreen()
    {
        _mediator.Send(Arg.Any<FetchCommodities>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Commodities()));
        _mediator.Send(Arg.Any<FetchQuotes>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IReadOnlyList<StockQuote>>(Quotes()));
        _mediator.Send(Arg.Any<SavePrices>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new SavePricesResult(4, 0)));

        _dbFactory.DatabaseChanged.Returns(_databaseChanged);
        var vm = new PricesScreenViewModel(_mediator, _dbFactory);
        var screen = new PricesScreen { ViewModel = vm };
        var window = UiTestHelpers.ShowInWindow(screen);
        UiTestHelpers.PumpUntil(() => vm.Rows.Count > 0 && !vm.IsBusy);
        return (window, screen, vm);
    }

    private void Screenshot(Window window, string name)
    {
        var path = window.SaveScreenshot(name);
        output.WriteLine($"Screenshot: {path}");
    }

    private static void Click(Button button)
    {
        button.IsEffectivelyEnabled.Should().BeTrue($"{button.Name} should be clickable");
        button.Command!.Execute(button.CommandParameter);
    }

    [AvaloniaFact]
    public void ShowsHeldCommoditiesOnLoad()
    {
        var (window, screen, _) = BuildScreen();
        Screenshot(window, "prices-1-loaded");

        var grid = screen.Find<DataGrid>("PricesGrid");
        var symbols = grid.VisibleRows().Select(r => r.CellTexts().ElementAt(0)).ToList();
        symbols.Should().Equal("MAPAX", "MCOAX", "MHCAX", "MLAAX", "MSXAX");
        screen.Find<TextBlock>("StatusText").Text.Should().Be("Loaded 6 commodities");
    }

    [AvaloniaFact]
    public void SaveButtonDisabledUntilQuotesFetched()
    {
        var (_, screen, _) = BuildScreen();

        screen.Find<IconButton>("SaveButton").IsEffectivelyEnabled.Should().BeFalse();
        screen.Find<IconButton>("FetchButton").IsEffectivelyEnabled.Should().BeTrue();
    }

    [AvaloniaFact]
    public void FetchFillsNewPricesInGrid()
    {
        var (window, screen, vm) = BuildScreen();

        Click(screen.Find<IconButton>("FetchButton"));
        UiTestHelpers.PumpUntil(() => vm.PendingCount > 0 && !vm.IsBusy);
        Screenshot(window, "prices-2-fetched");

        var mhcaxRow = screen.Find<DataGrid>("PricesGrid").VisibleRows()
            .Single(r => r.CellTexts().First() == "MHCAX");
        mhcaxRow.CellTexts().Should().Contain(["$4.97", "+0.20%"]);

        var msxaxRow = screen.Find<DataGrid>("PricesGrid").VisibleRows()
            .Single(r => r.CellTexts().First() == "MSXAX");
        msxaxRow.CellTexts().Should().Contain("No quote");

        screen.Find<IconButton>("SaveButton").Text.Should().Be("Save 4 Prices");
        screen.Find<IconButton>("SaveButton").IsEffectivelyEnabled.Should().BeTrue();
    }

    [AvaloniaFact]
    public void ShowAllCheckBoxRevealsZeroShareCommodities()
    {
        var (window, screen, _) = BuildScreen();

        screen.Find<CheckBox>("ShowAllCheckBox").IsChecked = true;
        UiTestHelpers.Pump();
        Screenshot(window, "prices-3-show-all");

        screen.Find<DataGrid>("PricesGrid").VisibleRows()
            .Should().Contain(r => r.CellTexts().First() == "MLABX");
    }

    [AvaloniaFact]
    public void SaveWritesPricesAndShowsResult()
    {
        var (window, screen, vm) = BuildScreen();
        Click(screen.Find<IconButton>("FetchButton"));
        UiTestHelpers.PumpUntil(() => vm.PendingCount > 0 && !vm.IsBusy);

        Click(screen.Find<IconButton>("SaveButton"));
        UiTestHelpers.PumpUntil(() => vm.StatusMessage.StartsWith("Saved") && !vm.IsBusy);
        Screenshot(window, "prices-4-saved");

        _mediator.Received(1).Send(Arg.Is<SavePrices>(s => s.Prices.Count == 4), Arg.Any<CancellationToken>());
        screen.Find<TextBlock>("StatusText").Text.Should().Be("Saved 4 prices");
    }

    [AvaloniaFact]
    public void SaveErrorShownInStatusLine()
    {
        var (window, screen, vm) = BuildScreen();
        _mediator.Send(Arg.Any<SavePrices>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GnuCashFileLockedException());
        Click(screen.Find<IconButton>("FetchButton"));
        UiTestHelpers.PumpUntil(() => vm.PendingCount > 0 && !vm.IsBusy);

        Click(screen.Find<IconButton>("SaveButton"));
        UiTestHelpers.PumpUntil(() => vm.IsError);
        Screenshot(window, "prices-5-locked-error");

        screen.Find<TextBlock>("StatusText").Text.Should().Contain("GnuCash has this file open");
    }

    [AvaloniaFact]
    public void OpeningADifferentBookReplacesRowsAndDropsFetchedPrices()
    {
        var (window, screen, vm) = BuildScreen();
        Click(screen.Find<IconButton>("FetchButton"));
        UiTestHelpers.PumpUntil(() => vm.PendingCount > 0 && !vm.IsBusy);
        _mediator.Send(Arg.Any<FetchCommodities>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<CommodityPriceInfo>
            {
                new("other", "MutualFunds", "VTSAX", "Total Stock Market Index", 10m, Usd, 140m, LastDate)
            }));

        _databaseChanged.OnNext("/Users/someone/other.gnucash");
        UiTestHelpers.PumpUntil(() => vm.Rows.Count == 1 && !vm.IsBusy);
        Screenshot(window, "prices-6-other-book");

        screen.Find<DataGrid>("PricesGrid").VisibleRows().Select(r => r.CellTexts().First())
            .Should().Equal("VTSAX");
        screen.Find<IconButton>("SaveButton").IsEffectivelyEnabled.Should().BeFalse();
    }
}
