using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using DynamicData;
using DynamicData.Aggregation;
using GnuCashUtils.Core;
using MediatR;
using ReactiveUI;
using ReactiveUI.Primitives.Reactive.Disposables;
using ReactiveUI.SourceGenerators;
using Serilog;
using Splat;
using ILogger = Serilog.ILogger;
using Unit = System.Reactive.Unit;

namespace GnuCashUtils.Nyl;

public partial class NylScreenViewModel : ViewModelBase, IActivatableViewModel
{
    private static readonly ILogger _log = Log.ForContext<NylScreenViewModel>();

    private readonly IMediator _mediator;
    private readonly IConfigService _configService;

    [Reactive] public partial string CsvFilePath { get; set; }
    [Reactive] public partial string StatusMessage { get; set; }
    [Reactive] public partial bool ShowOnlyErrors { get; set; }
    public Interaction<string, Unit> ShowError { get; } = new();

    private readonly SourceCache<NylRowViewModel, int> _source = new(row => row.Index);
    private readonly ReadOnlyObservableCollection<NylRowViewModel> _filteredRows;
    public ReadOnlyObservableCollection<NylRowViewModel> Rows => _filteredRows;

    [ObservableAsProperty] public partial int InvalidCount { get; }
    [ObservableAsProperty] public partial IReadOnlyCollection<Account> Accounts { get; }

    /// <summary>The children of the configured NYL parent account: one per brokerage account (IRA, SEP...).</summary>
    [ObservableAsProperty] public partial IReadOnlyCollection<Account> NylAccounts { get; }

    /// <summary>The account this file belongs to. Changing it re-resolves every row.</summary>
    [Reactive] public partial Account? SelectedNylAccount { get; set; }

    /// <summary>The account numbers found in the file, shown so you can sanity-check the dropdown choice.</summary>
    [Reactive] public partial string FileAccountNumbers { get; set; }
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }

    public ViewModelActivator Activator { get; } = new();

    private readonly IAccountStore _store;

    public NylScreenViewModel(IMediator? mediator = null, IConfigService? configService = null,
        IAccountStore? store = null)
    {
        CsvFilePath = "";
        StatusMessage = "";
        FileAccountNumbers = "";
        _configService = configService ?? Locator.Current.GetRequiredService<IConfigService>();
        _mediator = mediator ?? Locator.Current.GetRequiredService<IMediator>();
        _store = store ?? Locator.Current.GetRequiredService<IAccountStore>();

        _accountsHelper = _store.Accounts
            .Connect()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .ToSortedCollection(x => x.FullName)
            .ToProperty(this, x => x.Accounts, initialValue: []);

        _nylAccountsHelper = this.WhenAnyValue(x => x.Accounts)
            .Select(all => (IReadOnlyCollection<Account>)all
                .Where(a => a.Parent?.FullName == _configService.CurrentConfig.Nyl.Parent)
                .OrderBy(a => a.Name, StringComparer.Ordinal)
                .ToList())
            .ToProperty(this, x => x.NylAccounts, initialValue: []);

        this.WhenActivated((ContainerDisposable d) =>
        {
            d.Add(_accountsHelper);
            d.Add(_nylAccountsHelper);
        });

        // Picking (or changing) the account fills in the fund account for every row
        this.WhenAnyValue(x => x.SelectedNylAccount)
            .Skip(1)
            .Subscribe(_ => Resolve());

        var filter = this.WhenAnyValue(x => x.ShowOnlyErrors)
            .Select(onlyErrors => onlyErrors ? new Func<NylRowViewModel, bool>(row => !row.IsValid) : _ => true);

        _source.Connect()
            .AutoRefresh(x => x.IsValid)
            .Filter(filter)
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .SortAndBind(out _filteredRows, Comparer<NylRowViewModel>.Create((a, b) => a.Index.CompareTo(b.Index)))
            .Subscribe();

        var errorCount = _source.Connect()
            .AutoRefresh(x => x.IsValid)
            .Filter(row => !row.IsValid)
            .Count()
            .Publish()
            .RefCount();

        _invalidCountHelper = errorCount.ToProperty(this, x => x.InvalidCount);
        SaveCommand = ReactiveCommand.CreateFromTask(Save, canExecute: errorCount.Select(n => n == 0));
        SaveCommand.ThrownExceptions.Subscribe(ex =>
        {
            _log.Error(ex, "Saving NYL import failed");
            StatusMessage = "Save failed: " + ex.Message;
        });
    }

    private IReadOnlyList<NylCsvRow> _parsedRows = [];
    private IReadOnlyDictionary<string, string> _fundTickers = new Dictionary<string, string>();

    private void Resolve()
    {
        var config = _configService.CurrentConfig.Nyl;
        var accounts = Accounts;
        _source.Edit(updater =>
        {
            updater.Clear();
            for (var i = 0; i < _parsedRows.Count; i++)
            {
                var csvRow = _parsedRows[i];
                var resolution = NylResolver.Resolve(csvRow, config, SelectedNylAccount, accounts, _fundTickers);
                updater.AddOrUpdate(new NylRowViewModel(i, csvRow, resolution));
            }
        });
    }

    private async Task Save()
    {
        var dir = Path.GetDirectoryName(CsvFilePath) ?? "";
        var name = Path.GetFileNameWithoutExtension(CsvFilePath);
        var outputPath = Path.Combine(dir, $"{name}-categorized.csv");

        var transactions = _source.Items.OrderBy(r => r.Index).Select(r => r.ToTransaction()).ToList();
        await _mediator.Send(new WriteNylCsv(outputPath, transactions));
        StatusMessage = $"Saved {transactions.Count} transactions to {outputPath}";
    }

    public async Task LoadCsv(string filePath, CancellationToken token = default)
    {
        NylParseResult parsed;
        try
        {
            parsed = await _mediator.Send(new ParseNylCsvRequest(filePath), token);
        }
        catch (InvalidDataException ex)
        {
            await ShowError.Handle($"{Path.GetFileName(filePath)}: {ex.Message}");
            return;
        }

        var fundTickers = await _mediator.Send(new FetchFundAccounts(), token);

        CsvFilePath = filePath;
        _parsedRows = parsed.Rows;
        _fundTickers = fundTickers;
        FileAccountNumbers = string.Join(", ", parsed.Rows.Select(r => "****" + r.AccountNumber).Distinct());
        Resolve();

        _log.Information("Loaded {Count} NYL rows from {FilePath} ({Problems} unreadable lines)", parsed.Rows.Count,
            filePath, parsed.Problems.Count);
        StatusMessage = "";

        if (parsed.Problems.Count > 0)
            await ShowError.Handle("Some lines in the file were skipped:\n" +
                                   string.Join("\n", parsed.Problems.Select(p => "  - " + p)));
        else if (parsed.Rows.Count == 0)
            await ShowError.Handle($"No transactions were found in '{Path.GetFileName(filePath)}'.");
    }

    #region Design Mode

    public NylScreenViewModel()
    {
        _mediator = null!;
        _configService = null!;
        _store = null!;
        FileAccountNumbers = "****1111";
        CsvFilePath = "/Users/demo/Downloads/historyDownload-4.csv";
        StatusMessage = "";
        _source.Connect()
            .SortAndBind(out _filteredRows, Comparer<NylRowViewModel>.Create((a, b) => a.Index.CompareTo(b.Index)))
            .Subscribe();
        _accountsHelper = Observable.Return((IReadOnlyCollection<Account>)[]).ToProperty(this, x => x.Accounts);
        _nylAccountsHelper = Observable.Return((IReadOnlyCollection<Account>)[]).ToProperty(this, x => x.NylAccounts);
        _invalidCountHelper = Observable.Return(0).ToProperty(this, x => x.InvalidCount);
        SaveCommand = ReactiveCommand.Create(() => { });
    }

    #endregion
}
