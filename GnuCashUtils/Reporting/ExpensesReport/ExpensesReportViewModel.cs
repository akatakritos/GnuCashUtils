using System;
using System.Collections.Generic;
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

namespace GnuCashUtils.Reporting.ExpensesReport;

public record CompareOption(CompareMode Mode, string Label)
{
    public override string ToString() => Label;
}

public partial class ExpensesReportViewModel : ViewModelBase, IReport, IActivatableViewModel
{
    private static readonly ILogger _log = Log.ForContext<ExpensesReportViewModel>();

    public string Name { get; } = "Expenses";
    public ReactiveCommand<Unit, Unit> ExecuteCommand { get; }

    public ReportDateRange Range { get; }
    public AccountSelection Accounts { get; } = new();

    public IReadOnlyList<CompareOption> CompareOptions { get; } =
    [
        new(CompareMode.PreviousPeriod, "Previous period"),
        new(CompareMode.SamePeriodLastYear, "Same period last year"),
        new(CompareMode.None, "Don't compare"),
    ];

    [Reactive] public partial CompareOption SelectedCompare { get; set; }

    /// <summary>Fold sub-accounts into their category (Food:Groceries into Food) in the pie and table.</summary>
    [Reactive] public partial bool GroupByCategory { get; set; }

    public ViewModelActivator Activator { get; } = new();

    private readonly IMediator _mediator = null!;

    public ExpensesReportViewModel(IMediator mediator, TimeProvider? timeProvider = null)
    {
        _mediator = mediator;
        Range = new ReportDateRange(timeProvider);
        SelectedCompare = CompareOptions[0];
        GroupByCategory = true;

        // A backwards range, or no accounts at all, can't produce a report
        var canExecute = Range.IsValid.CombineLatest(
            this.WhenAnyValue(x => x.Accounts.SelectedCount), (valid, count) => valid && count > 0);
        ExecuteCommand = ReactiveCommand.CreateFromTask(OnExecute, canExecute);

        this.WhenActivated((ContainerDisposable d) =>
        {
            d.Add(Observable.FromAsync(ct => _mediator.Send(new FetchReportAccounts(["EXPENSE"]), ct))
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(Accounts.Load, ex => _log.Error(ex, "Could not load the expense accounts")));
        });
    }

    private Task OnExecute()
    {
        // Read on the UI thread, then do the work off it
        var request = new ExecuteExpensesReport(
            DateOnly.FromDateTime(Range.From!.Value),
            DateOnly.FromDateTime(Range.To!.Value),
            Accounts.SelectedAccounts.Select(a => a.Guid).ToList(),
            SelectedCompare.Mode,
            GroupByCategory);
        return Task.Run(() => _mediator.Send(request));
    }

    #region designer
    public ExpensesReportViewModel()
    {
        ExecuteCommand = null!;
        Range = new ReportDateRange();
        SelectedCompare = CompareOptions[0];
    }
    #endregion
}
