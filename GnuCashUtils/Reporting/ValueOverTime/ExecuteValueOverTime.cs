using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GnuCashUtils.Core;
using GnuCashUtils.Reporting.InvestmentReport;
using HandlebarsDotNet;
using MediatR;

namespace GnuCashUtils.Reporting.ValueOverTime;

/// <param name="From">First day of the chart, or null to start at your first entry.</param>
/// <param name="To">Last day of the chart, or null for today.</param>
/// <param name="Open">Render to a temp file and open it. Tests pass false and just use the returned data.</param>
public record ExecuteValueOverTime(DateOnly? From = null, DateOnly? To = null, bool Open = true) : IRequest<ValueOverTimeData>;

public class ExecuteValueOverTimeHandler(IDbConnectionFactory db) : IRequestHandler<ExecuteValueOverTime, ValueOverTimeData>
{
    public async Task<ValueOverTimeData> Handle(ExecuteValueOverTime request, CancellationToken cancellationToken)
    {
        var (splits, accounts, prices) = await Task.Run(() => ExecuteInvestmentReportHandler.Load(db), cancellationToken);
        var data = ValueOverTimeBuilder.Build(splits, accounts, prices, request.From, request.To ?? DateOnly.FromDateTime(DateTime.Today));

        if (request.Open)
        {
            var template = Handlebars.Compile(File.ReadAllText(TemplateResolver.Resolve("ValueOverTimeTemplate.html.hbs")));
            var tempFile = Path.Combine(Path.GetTempPath(), $"ValueOverTime_{Guid.NewGuid():N}.html");
            File.WriteAllText(tempFile, template(ValueOverTimePage.From(data)));
            Process.Start(new ProcessStartInfo(tempFile) { UseShellExecute = true });
        }

        return data;
    }
}

/// <summary>Pre-formatted values for the HTML template.</summary>
public class ValueOverTimePage
{
    public required string Title { get; init; }
    /// <summary>Data for the d3 chart, as JSON that is safe to put inside a script tag.</summary>
    public required string ChartJson { get; init; }
    public required IReadOnlyList<LegendItem> Legend { get; init; }
    public required IReadOnlyList<string> OwnerNames { get; init; }
    public required IReadOnlyList<TableRow> Rows { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
    public bool HasNotes => Notes.Count > 0;

    public record LegendItem(string Name, string Color, string Value);
    public record TableRow(string Date, IReadOnlyList<string> Cells, string Total, string PutIn);

    public static ValueOverTimePage From(ValueOverTimeData d)
    {
        var last = d.Points[^1];
        string M(decimal v) => v.ToString("C0", System.Globalization.CultureInfo.GetCultureInfo("en-US"));

        // Table: the start, each year end, and the end date
        var rows = d.Points
            .Where((p, i) => i == 0 || i == d.Points.Count - 1 || (p.Date.Month == 12 && p.Date.Day == 31))
            .Select(p => new TableRow(p.Date.ToString("MMM d, yyyy"), d.Owners.Select(o => M(p.ByOwner.GetValueOrDefault(o))).ToList(), M(p.Total), M(p.NetPutIn)))
            .ToList();

        return new ValueOverTimePage
        {
            Title = $"{d.From:MMM d, yyyy} to {d.To:MMM d, yyyy}",
            ChartJson = ChartData(d),
            Legend = d.Owners.Select((o, i) => new LegendItem(o, ChartPalette.ColorFor(i), M(last.ByOwner.GetValueOrDefault(o)))).ToList(),
            OwnerNames = d.Owners,
            Rows = rows,
            Notes = d.Notes,
        };
    }

    private record ChartOwner(string Name, string Color);
    private record ChartPoint(string Date, Dictionary<string, decimal> Values, decimal Total, decimal PutIn);

    public static string ChartData(ValueOverTimeData d) => System.Text.Json.JsonSerializer.Serialize(new
    {
        owners = d.Owners.Select((o, i) => new ChartOwner(o, ChartPalette.ColorFor(i))),
        points = d.Points.Select(p => new ChartPoint(p.Date.ToString("yyyy-MM-dd"),
            p.ByOwner.ToDictionary(kv => kv.Key, kv => Math.Round(kv.Value, 2)), Math.Round(p.Total, 2), Math.Round(p.NetPutIn, 2))),
    }, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });
}
