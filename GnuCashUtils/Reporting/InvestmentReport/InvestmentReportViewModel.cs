using System;
using System.Reactive.Linq;
using System.Threading.Tasks;
using GnuCashUtils.Core;
using MediatR;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Unit = System.Reactive.Unit;

namespace GnuCashUtils.Reporting.InvestmentReport;

public partial class InvestmentReportViewModel : ViewModelBase, IReport
{
    public string Name { get; } = "Investment Earnings";
    public ReactiveCommand<Unit, Unit> ExecuteCommand { get; }

    /// <summary>First day of the period. Empty means everything since tracking began.</summary>
    [Reactive] public partial DateTime? From { get; set; }

    /// <summary>Last day of the period.</summary>
    [Reactive] public partial DateTime? To { get; set; }

    public ReactiveCommand<Unit, Unit> AllTimeCommand { get; }
    public ReactiveCommand<Unit, Unit> ThisYearCommand { get; }
    public ReactiveCommand<Unit, Unit> LastYearCommand { get; }

    private readonly IMediator _mediator = null!;
    private readonly TimeProvider _time = TimeProvider.System;

    public InvestmentReportViewModel(IMediator mediator, TimeProvider? timeProvider = null)
    {
        _mediator = mediator;
        _time = timeProvider ?? TimeProvider.System;

        var today = Today();
        To = today;

        AllTimeCommand = ReactiveCommand.Create(() =>
        {
            From = null;
            To = Today();
        });
        ThisYearCommand = ReactiveCommand.Create(() =>
        {
            var t = Today();
            From = new DateTime(t.Year, 1, 1);
            To = t;
        });
        LastYearCommand = ReactiveCommand.Create(() =>
        {
            var year = Today().Year - 1;
            From = new DateTime(year, 1, 1);
            To = new DateTime(year, 12, 31);
        });

        // A period that ends before it starts can't produce a report
        var canExecute = this.WhenAnyValue(x => x.From, x => x.To,
            (from, to) => from == null || to == null || from <= to);
        ExecuteCommand = ReactiveCommand.CreateFromTask(OnExecute, canExecute);
    }

    private DateTime Today() => _time.GetLocalNow().DateTime.Date;

    private Task OnExecute()
    {
        // Read on the UI thread, then do the work off it
        var request = new ExecuteInvestmentReport(
            From == null ? null : DateOnly.FromDateTime(From.Value),
            To == null ? null : DateOnly.FromDateTime(To.Value));
        return Task.Run(() => _mediator.Send(request));
    }

    #region designer
    public InvestmentReportViewModel()
    {
        ExecuteCommand = null!;
        AllTimeCommand = null!;
        ThisYearCommand = null!;
        LastYearCommand = null!;
    }
    #endregion
}
