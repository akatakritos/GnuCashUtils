using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading.Tasks;
using DynamicData;
using DynamicData.Aggregation;
using DynamicData.Binding;
using GnuCashUtils.Core;
using MediatR;
using ReactiveUI.Primitives.Reactive.Disposables;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Unit = System.Reactive.Unit;

namespace GnuCashUtils.Prices;

/// <summary>
/// Result of <see cref="PricesScreenViewModel.SaveCommand"/>: what was written, plus the reloaded commodities.
/// </summary>
public record SaveOutcome(SavePricesResult Result, List<CommodityPriceInfo> Commodities);

public partial class PricesScreenViewModel : ViewModelBase, IActivatableViewModel
{
    private readonly SourceCache<PriceRow, string> _rowsCache = new(x => x.CommodityGuid);
    private readonly ReadOnlyObservableCollection<PriceRow> _rows;

    /// <summary>
    /// True while any command is running. Every command's canExecute is gated on this so Load,
    /// Fetch and Save never overlap (e.g. a reload wiping quotes that were just fetched).
    /// </summary>
    private readonly BehaviorSubject<bool> _busy = new(false);

    /// <summary>
    /// Commodities currently shown in the grid, sorted by symbol.
    /// </summary>
    public ReadOnlyObservableCollection<PriceRow> Rows => _rows;

    /// <summary>
    /// When false, commodities with no shares held (sold funds, old share classes) are hidden.
    /// </summary>
    [Reactive] public partial bool ShowAllCommodities { get; set; }

    [Reactive] public partial string StatusMessage { get; set; } = "";
    [Reactive] public partial bool IsError { get; set; }

    /// <summary>
    /// Number of visible rows with a fetched price that's checked for saving.
    /// </summary>
    [ObservableAsProperty] public partial int PendingCount { get; }

    [ObservableAsProperty] public partial bool IsBusy { get; }

    /// <summary>
    /// Why Fetch Quotes can't be used (a missing or placeholder Tiingo key), or null when it can.
    /// </summary>
    public string? FetchDisabledReason { get; }

    public ReactiveCommand<Unit, List<CommodityPriceInfo>> LoadCommand { get; }
    public ReactiveCommand<Unit, IReadOnlyList<StockQuote>> FetchCommand { get; }

    /// <summary>
    /// Saves pending prices then reloads, as one operation so the screen stays busy until the
    /// grid reflects what was saved.
    /// </summary>
    public ReactiveCommand<Unit, SaveOutcome> SaveCommand { get; }

    public ViewModelActivator Activator { get; } = new();

    public PricesScreenViewModel(IMediator mediator, IConfigService configService)
    {
        FetchDisabledReason = ConfigValidator.TiingoKeyProblem(configService.CurrentConfig);
        var canFetch = Observable.Return(FetchDisabledReason == null);

        // Handlers do synchronous Dapper work, so run them off the UI thread
        Task<List<CommodityPriceInfo>> FetchCommodities(System.Threading.CancellationToken ct) =>
            Task.Run(() => mediator.Send(new FetchCommodities(), ct), ct);

        var visibleFilter = this.WhenAnyValue(x => x.ShowAllCommodities)
            .Select(showAll => (Func<PriceRow, bool>)(row => showAll || row.Shares != 0));

        // No ObserveOn in these pipelines: the cache is only edited from command results, which
        // ReactiveCommand already delivers on RxSchedulers.MainThreadScheduler. Binding synchronously keeps
        // Rows in step with the cache.
        var visibleRows = _rowsCache.Connect()
            .AutoRefresh(x => x.IsPending)
            .Filter(visibleFilter)
            .Publish();

        visibleRows
            .SortAndBind(out _rows, SortExpressionComparer<PriceRow>.Ascending(x => x.Symbol))
            .Subscribe();

        _pendingCountHelper = visibleRows
            .Filter(x => x.IsPending)
            .Count()
            .ToProperty(this, x => x.PendingCount);

        var hasRows = visibleRows.Filter(x => x.QuoteEnabled).Count().StartWith(0).Select(c => c > 0);
        var idle = _busy.Select(b => !b);

        LoadCommand = ReactiveCommand.CreateFromTask(FetchCommodities, idle);

        FetchCommand = ReactiveCommand.CreateFromTask(ct =>
            {
                var symbols = Rows.Where(r => r.QuoteEnabled).Select(r => r.Symbol).ToList();
                return Task.Run(() => mediator.Send(new FetchQuotes(symbols), ct), ct);
            },
            hasRows.CombineLatest(idle, canFetch, (rows, isIdle, ready) => rows && isIdle && ready));

        SaveCommand = ReactiveCommand.CreateFromTask(async ct =>
            {
                // Runs on the UI thread up to the first await, so reading Rows here is safe
                var prices = Rows.Where(r => r.IsPending)
                    .Select(r => new NewPrice(r.CommodityGuid, r.CurrencyGuid, r.NewPriceDate!.Value, r.NewPrice!.Value))
                    .ToList();
                var saved = await Task.Run(() => mediator.Send(new SavePrices(prices), ct), ct);
                return new SaveOutcome(saved, await FetchCommodities(ct));
            },
            this.WhenAnyValue(x => x.PendingCount).CombineLatest(idle, (count, isIdle) => count > 0 && isIdle));

        visibleRows.Connect();

        Observable.CombineLatest(LoadCommand.IsExecuting, FetchCommand.IsExecuting, SaveCommand.IsExecuting,
                (load, fetch, save) => load || fetch || save)
            .DistinctUntilChanged()
            .Subscribe(_busy);
        _isBusyHelper = _busy.ToProperty(this, x => x.IsBusy);

        LoadCommand.Subscribe(commodities =>
        {
            ReplaceRows(commodities);
            SetStatus($"Loaded {commodities.Count} commodities", isError: false);
        });
        FetchCommand.Subscribe(OnQuotesFetched);
        SaveCommand.Subscribe(OnSaved);

        LoadCommand.ThrownExceptions
            .Merge(FetchCommand.ThrownExceptions)
            .Merge(SaveCommand.ThrownExceptions)
            .Subscribe(ex => SetStatus(ex.Message, isError: true));

        this.WhenActivated((ContainerDisposable _) =>
        {
            // The screen is cached by MainWindow, so only load the first time it's shown;
            // otherwise switching tabs would throw away fetched-but-unsaved prices.
            // Deliberately not DisposeWith: disposing an Execute() subscription cancels the command,
            // so leaving the screen mid-load would leave it empty.
            if (_rowsCache.Count == 0)
                Observable.Return(Unit.Default).InvokeCommand(LoadCommand);
        });
    }

    private void ReplaceRows(List<CommodityPriceInfo> commodities)
    {
        _rowsCache.Edit(updater =>
        {
            updater.Clear();
            updater.AddOrUpdate(commodities.Select(PriceRow.FromInfo));
        });
    }

    private void OnQuotesFetched(IReadOnlyList<StockQuote> quotes)
    {
        var bySymbol = QuoteMatcher.BySymbol(quotes);

        // Snapshot: changing row properties refreshes the bound collection we'd be iterating
        var rows = Rows.Where(r => r.QuoteEnabled).ToList();
        var missing = new List<string>();
        foreach (var row in rows)
        {
            if (bySymbol.TryGetValue(row.Symbol, out var quote))
            {
                row.NewPrice = quote.Price;
                row.NewPriceDate = quote.Date;
                row.FetchError = null;
                row.Include = true;
            }
            else
            {
                row.NewPrice = null;
                row.NewPriceDate = null;
                row.FetchError = "No quote";
                row.Include = false;
                missing.Add(row.Symbol);
            }
        }

        var found = rows.Count - missing.Count;
        var dates = rows.Where(r => r.NewPriceDate != null).Select(r => r.NewPriceDate!.Value).Distinct().ToList();
        var message = $"Fetched {found} quotes";
        if (dates.Count == 1)
            message += $" for {dates[0]}";
        if (missing.Count > 0)
            message += $", no quote for {string.Join(", ", missing)}";
        SetStatus(message, isError: false);
    }

    private void OnSaved(SaveOutcome outcome)
    {
        ReplaceRows(outcome.Commodities);
        var message = $"Saved {outcome.Result.Inserted} prices";
        if (outcome.Result.Skipped > 0)
            message += $", skipped {outcome.Result.Skipped} that already had a price for that day";
        SetStatus(message, isError: false);
    }

    private void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        IsError = isError;
    }
}

public partial class PriceRow : ViewModelBase
{
    public string CommodityGuid { get; }
    public string CurrencyGuid { get; }
    public string Symbol { get; }
    public string Name { get; }
    public decimal Shares { get; }
    public decimal? LastPrice { get; }
    public DateOnly? LastPriceDate { get; }

    /// <summary>
    /// False for commodities with no online quote source (e.g. a 401k collective trust): their price is typed in.
    /// </summary>
    public bool QuoteEnabled { get; }

    public bool IsManual => !QuoteEnabled;

    /// <summary>
    /// What the user typed for a manual row. A valid positive number becomes today's price; anything else clears it.
    /// </summary>
    [Reactive] public partial string? ManualPriceText { get; set; }

    [Reactive] public partial decimal? NewPrice { get; set; }
    [Reactive] public partial DateOnly? NewPriceDate { get; set; }
    [Reactive] public partial bool Include { get; set; }
    [Reactive] public partial string? FetchError { get; set; }

    /// <summary>
    /// True when this row has a fetched price that should be written to GnuCash.
    /// </summary>
    [ObservableAsProperty] public partial bool IsPending { get; }

    /// <summary>
    /// Fractional change from the last stored price to the fetched price (0.01 = 1%).
    /// </summary>
    [ObservableAsProperty] public partial decimal? Change { get; }

    /// <summary>
    /// Market value of the holding at the newest known price.
    /// </summary>
    [ObservableAsProperty] public partial decimal? MarketValue { get; }

    // The fixed fields are assigned before the pipelines below are built: WhenAnyValue emits the
    // current value on subscribe, so the derived properties must see LastPrice and Shares already set.
    public PriceRow(CommodityPriceInfo info)
    {
        CommodityGuid = info.CommodityGuid;
        CurrencyGuid = info.CurrencyGuid;
        Symbol = info.Symbol;
        Name = info.Name;
        Shares = info.Shares;
        LastPrice = info.LastPrice;
        LastPriceDate = info.LastPriceDate;
        QuoteEnabled = info.QuoteEnabled;

        if (!QuoteEnabled)
        {
            this.WhenAnyValue(x => x.ManualPriceText)
                .Skip(1)
                .Subscribe(text =>
                {
                    if (decimal.TryParse(text?.Trim().TrimStart('$'), System.Globalization.NumberStyles.Number,
                            System.Globalization.CultureInfo.CurrentCulture, out var price) && price > 0)
                    {
                        NewPrice = price;
                        NewPriceDate = DateOnly.FromDateTime(DateTime.Today);
                        Include = true;
                    }
                    else
                    {
                        NewPrice = null;
                        NewPriceDate = null;
                        Include = false;
                    }
                });
        }

        // DistinctUntilChanged: AutoRefresh on IsPending re-filters and re-sorts the grid, so only
        // announce real flips rather than every edit to an input.
        _isPendingHelper = this.WhenAnyValue(x => x.Include, x => x.NewPrice, x => x.NewPriceDate,
                (include, price, date) => include && price is > 0 && date != null)
            .DistinctUntilChanged()
            .ToProperty(this, x => x.IsPending);

        _changeHelper = this.WhenAnyValue(x => x.NewPrice)
            .Select(price => price is { } p && LastPrice is > 0 ? (p - LastPrice.Value) / LastPrice.Value : (decimal?)null)
            .DistinctUntilChanged()
            .ToProperty(this, x => x.Change);

        _marketValueHelper = this.WhenAnyValue(x => x.NewPrice)
            .Select(price => (price ?? LastPrice) is { } p ? p * Shares : (decimal?)null)
            .DistinctUntilChanged()
            .ToProperty(this, x => x.MarketValue);
    }

    public static PriceRow FromInfo(CommodityPriceInfo info) => new(info);
}
