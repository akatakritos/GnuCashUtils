using System;
using System.Reactive;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using GnuCashUtils.Core;

namespace GnuCashUtils.Reporting.Shared;

/// <summary>A from/to date pair with buttons for the ranges people usually want.</summary>
public partial class ReportDateRange : ViewModelBase
{
    [Reactive] public partial DateTime? From { get; set; }
    [Reactive] public partial DateTime? To { get; set; }

    public ReactiveCommand<Unit, Unit> ThisMonthCommand { get; }
    public ReactiveCommand<Unit, Unit> LastMonthCommand { get; }
    public ReactiveCommand<Unit, Unit> ThisYearCommand { get; }
    public ReactiveCommand<Unit, Unit> LastYearCommand { get; }
    public ReactiveCommand<Unit, Unit> Last12MonthsCommand { get; }

    /// <summary>True while both dates are set and the start is on or before the end.</summary>
    public IObservable<bool> IsValid { get; }

    private readonly TimeProvider _time;

    /// <summary>Starts on last month, the latest period that is complete.</summary>
    public ReportDateRange(TimeProvider? timeProvider = null)
    {
        _time = timeProvider ?? TimeProvider.System;

        ThisMonthCommand = ReactiveCommand.Create(() =>
        {
            var t = Today();
            Set(new DateTime(t.Year, t.Month, 1), t);
        });
        LastMonthCommand = ReactiveCommand.Create(SetLastMonth);
        ThisYearCommand = ReactiveCommand.Create(() =>
        {
            var t = Today();
            Set(new DateTime(t.Year, 1, 1), t);
        });
        LastYearCommand = ReactiveCommand.Create(() =>
        {
            var year = Today().Year - 1;
            Set(new DateTime(year, 1, 1), new DateTime(year, 12, 31));
        });
        Last12MonthsCommand = ReactiveCommand.Create(() =>
        {
            var t = Today();
            Set(t.AddYears(-1).AddDays(1), t);
        });

        IsValid = this.WhenAnyValue(x => x.From, x => x.To,
            (from, to) => from != null && to != null && from <= to);

        SetLastMonth();
    }

    private DateTime Today() => _time.GetLocalNow().DateTime.Date;

    private void SetLastMonth()
    {
        var first = new DateTime(Today().Year, Today().Month, 1).AddMonths(-1);
        Set(first, first.AddMonths(1).AddDays(-1));
    }

    private void Set(DateTime from, DateTime to)
    {
        From = from;
        To = to;
    }
}
