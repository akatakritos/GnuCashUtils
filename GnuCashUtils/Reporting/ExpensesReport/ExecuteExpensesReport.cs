using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using GnuCashUtils.Core;
using GnuCashUtils.Reporting.Shared;
using GnuCashUtils.Reporting.ValueOverTime;
using MediatR;

namespace GnuCashUtils.Reporting.ExpensesReport;

/// <param name="AccountGuids">The expense accounts to include.</param>
/// <param name="GroupByCategory">Fold sub-accounts into their category, e.g. Food:Groceries into Food.</param>
/// <param name="Open">Render to a temp file and open it. Tests pass false and just use the returned data.</param>
public record ExecuteExpensesReport(
    DateOnly From, DateOnly To, IReadOnlyList<string> AccountGuids,
    CompareMode Compare = CompareMode.PreviousPeriod, bool GroupByCategory = true, bool Open = true)
    : IRequest<ExpensesReportData>;

public class ExecuteExpensesReportHandler(IDbConnectionFactory db) : IRequestHandler<ExecuteExpensesReport, ExpensesReportData>
{
    public async Task<ExpensesReportData> Handle(ExecuteExpensesReport request, CancellationToken cancellationToken)
    {
        var splits = await Task.Run(() => Load(db, request), cancellationToken);
        var data = ExpensesReportBuilder.Build(splits, request.From, request.To, request.Compare, request.GroupByCategory);

        if (request.Open)
            HtmlReport.Open("ExpensesReport", "ExpensesReportTemplate.html.hbs", ExpensesReportPage.From(data));

        return data;
    }

    /// <summary>Splits on the chosen accounts in the period and, when comparing, in the period it is compared with.</summary>
    public static List<ExpenseSplit> Load(IDbConnectionFactory db, ExecuteExpensesReport request)
    {
        if (request.AccountGuids.Count == 0) return [];

        var names = FetchReportAccountsHandler.Load(db, ["EXPENSE"])
            .Where(a => request.AccountGuids.Contains(a.Guid))
            .ToDictionary(a => a.Guid, a => a.FullName);

        var start = request.From;
        var end = request.To;
        if (ComparePeriods.For(request.From, request.To, request.Compare) is { } previous)
        {
            if (previous.From < start) start = previous.From;
            if (previous.To > end) end = previous.To;
        }

        using var connection = db.GetConnection();
        // post_date is stored as 'yyyy-MM-dd HH:mm:ss', so comparing against plain dates works as text
        var rows = connection.Query<SplitRow>(
            @"select t.post_date, s.account_guid, s.value_num, s.value_denom
              from splits s
              join transactions t on t.guid = s.tx_guid
              where s.account_guid in @guids and t.post_date >= @start and t.post_date < @endExclusive",
            new
            {
                guids = names.Keys.ToList(),
                start = start.ToString("yyyy-MM-dd"),
                endExclusive = end.AddDays(1).ToString("yyyy-MM-dd"),
            });

        return rows
            .Select(r => new ExpenseSplit(DateOnly.FromDateTime(DateTime.Parse(r.PostDate)), names[r.AccountGuid], r.ValueNum / r.ValueDenom))
            .ToList();
    }

    private class SplitRow
    {
        public string PostDate { get; set; } = "";
        public string AccountGuid { get; set; } = "";
        public decimal ValueNum { get; set; }
        public decimal ValueDenom { get; set; }
    }
}

/// <summary>Pre-formatted values for the HTML template.</summary>
public class ExpensesReportPage
{
    public required string Period { get; init; }
    public required string Total { get; init; }
    public required bool HasComparison { get; init; }
    public string? PreviousPeriod { get; init; }
    public string? PreviousTotal { get; init; }
    public string? Change { get; init; }
    /// <summary>"up" when spending rose, "down" when it fell, for coloring.</summary>
    public string? ChangeClass { get; init; }
    public required IReadOnlyList<TableRow> Rows { get; init; }
    public required IReadOnlyList<LegendItem> Legend { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
    public bool HasNotes => Notes.Count > 0;
    /// <summary>Data for the d3 charts, as JSON that is safe to put inside a script tag.</summary>
    public required string ChartJson { get; init; }

    public record TableRow(string Name, string Amount, string Share, string Previous, string Change, string ChangeClass);
    public record LegendItem(string Name, string Color, string Amount, string Share);

    /// <summary>Slices the pie shows before the rest are combined into "Other".</summary>
    public const int MaxSlices = 8;

    public static ExpensesReportPage From(ExpensesReportData d)
    {
        var hasPrevious = d.HasPrevious;

        // Only money spent can be a slice. A category with refunds exceeding spending is in the table but not the pie
        var spent = d.Categories.Where(c => c.Amount > 0).ToList();
        var spentTotal = spent.Sum(c => c.Amount);
        var slices = spent.Take(MaxSlices).Select(c => new Slice(c.Name, c.Amount)).ToList();
        if (spent.Count > MaxSlices)
            slices.Add(new Slice($"Other ({spent.Count - MaxSlices} more)", spent.Skip(MaxSlices).Sum(c => c.Amount)));

        string Share(decimal amount) => spentTotal > 0 ? (amount / spentTotal).ToString("P1", System.Globalization.CultureInfo.GetCultureInfo("en-US")) : "";

        var legend = slices.Select((s, i) => new LegendItem(
            s.Name, s.Name.StartsWith("Other (") ? OtherColor : ChartPalette.ColorFor(i), ReportFormat.Money(s.Amount), Share(s.Amount))).ToList();

        var notes = new List<string>();
        if (d.Categories.Any(c => c.Amount < 0))
            notes.Add("Some categories came out negative because of refunds. They are in the table but not in the pie chart.");
        if (d.Total == 0 && d.Categories.Count == 0)
            notes.Add("No spending was recorded in this period for the selected accounts.");

        var change = d.PreviousTotal is { } previousTotal ? d.Total - previousTotal : (decimal?)null;

        return new ExpensesReportPage
        {
            Period = ReportFormat.Period(d.From, d.To),
            Total = ReportFormat.Money(d.Total),
            HasComparison = hasPrevious,
            PreviousPeriod = hasPrevious ? ReportFormat.Period(d.PreviousFrom!.Value, d.PreviousTo!.Value) : null,
            PreviousTotal = d.PreviousTotal is { } pt ? ReportFormat.Money(pt) : null,
            Change = change is { } c ? ChangeText(c, d.PreviousTotal!.Value) : null,
            ChangeClass = change is { } cc ? ChangeClassFor(cc) : null,
            Rows = d.Categories.Select(c => new TableRow(
                c.Name,
                ReportFormat.Money(c.Amount),
                c.Amount > 0 ? Share(c.Amount) : "",
                c.Previous is { } p ? ReportFormat.Money(p) : "",
                c.Previous is { } prev ? ChangeText(c.Amount - prev, prev) : "",
                c.Previous is { } prev2 ? ChangeClassFor(c.Amount - prev2) : "")).ToList(),
            Legend = legend,
            Notes = notes,
            ChartJson = ChartData(d, slices, legend),
        };
    }

    private const string OtherColor = "#9E9E9E";

    private record Slice(string Name, decimal Amount);

    /// <summary>"+$120.00 (+12.5%)". The percentage is left out when there was nothing to compare with.</summary>
    private static string ChangeText(decimal change, decimal previous)
    {
        var sign = change > 0 ? "+" : change < 0 ? "\u2212" : "";
        var text = $"{sign}{ReportFormat.Money(Math.Abs(change))}";
        if (previous != 0)
            text += $" ({sign}{Math.Abs(change / previous).ToString("P0", System.Globalization.CultureInfo.GetCultureInfo("en-US"))})";
        return text;
    }

    private static string ChangeClassFor(decimal change) => change > 0 ? "up" : change < 0 ? "down" : "";

    private record ChartBucket(string Label, decimal Amount, string? PreviousLabel, decimal? Previous);
    private record ChartSlice(string Name, decimal Amount, string Color, string Share);

    private static string ChartData(ExpensesReportData d, List<Slice> slices, List<LegendItem> legend) => JsonSerializer.Serialize(new
    {
        hasPrevious = d.HasPrevious,
        bucketSize = d.BucketSize.ToString().ToLowerInvariant(),
        buckets = d.Buckets.Select(b => new ChartBucket(b.Label, Math.Round(b.Amount, 2), b.PreviousLabel, b.Previous is { } p ? Math.Round(p, 2) : null)),
        slices = slices.Select((s, i) => new ChartSlice(s.Name, Math.Round(s.Amount, 2), legend[i].Color, legend[i].Share)),
    }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
}
