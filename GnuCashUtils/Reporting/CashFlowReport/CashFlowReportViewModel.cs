using System;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using GnuCashUtils.Core;
using GnuCashUtils.Reporting.Shared;
using MediatR;
using ReactiveUI;
using ReactiveUI.Primitives.Reactive.Disposables;
using ReactiveUI.SourceGenerators;
using Serilog;
using Unit = System.Reactive.Unit;

namespace GnuCashUtils.Reporting.CashFlowReport;

public partial class CashFlowReportViewModel : ViewModelBase, IReport, IActivatableViewModel
{
    private static readonly ILogger _log = Log.ForContext<CashFlowReportViewModel>();

    public string Name { get; } = "Cash Flow (Sankey)";
    public ReactiveCommand<Unit, Unit> ExecuteCommand { get; }

    public ReportDateRange Range { get; }
    public AccountSelection Accounts { get; } = new();

    /// <summary>Fold sub-accounts into their category (Food:Groceries into Food) in the diagram.</summary>
    [Reactive] public partial bool GroupByCategory { get; set; }

    /// <summary>Count credit cards as part of the bank account that pays them, instead of as debt.</summary>
    [Reactive] public partial bool CardsPaidInFull { get; set; }

    public ViewModelActivator Activator { get; } = new();

    private readonly IMediator _mediator = null!;

    public CashFlowReportViewModel(IMediator mediator, TimeProvider? timeProvider = null)
    {
        _mediator = mediator;
        Range = new ReportDateRange(timeProvider);
        GroupByCategory = true;
        CardsPaidInFull = true;

        // A backwards range, or no accounts at all, can't produce a report
        var canExecute = Range.IsValid.CombineLatest(
            this.WhenAnyValue(x => x.Accounts.SelectedCount), (valid, count) => valid && count > 0);
        ExecuteCommand = ReactiveCommand.CreateFromTask(OnExecute, canExecute);

        this.WhenActivated((ContainerDisposable d) =>
        {
            d.Add(Observable.FromAsync(ct => _mediator.Send(new FetchReportAccounts(ExecuteCashFlowReportHandler.Kinds.Keys.ToList()), ct))
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(Accounts.Load, ex => _log.Error(ex, "Could not load the accounts for the cash flow report")));
        });
    }

    private Task OnExecute()
    {
        // Read on the UI thread, then do the work off it
        var request = new ExecuteCashFlowReport(
            DateOnly.FromDateTime(Range.From!.Value),
            DateOnly.FromDateTime(Range.To!.Value),
            Accounts.SelectedAccounts.Select(a => a.Guid).ToList(),
            GroupByCategory,
            CardsPaidInFull);
        return Task.Run(() => _mediator.Send(request));
    }

    #region designer
    public CashFlowReportViewModel()
    {
        ExecuteCommand = null!;
        Range = new ReportDateRange();
    }
    #endregion
}
