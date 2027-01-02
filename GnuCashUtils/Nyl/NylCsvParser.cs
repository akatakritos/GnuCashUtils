using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CsvHelper;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediatR;

namespace GnuCashUtils.Nyl;

/// <summary>One purchase line from a New York Life history download.</summary>
/// <param name="TransactionType">The type with any trailing per-share rate removed, e.g. "INCOME REINVEST".</param>
/// <param name="Rate">The per-share distribution rate that NYL appends to reinvestment types, if any.</param>
/// <param name="RawType">The Transaction Type column exactly as the file has it, rate included. Used as the description.</param>
public record NylCsvRow(
    int RowNumber,
    DateOnly Date,
    string FundName,
    string Ticker,
    string AccountNumber,
    string TransactionType,
    decimal? Rate,
    decimal Shares,
    decimal Nav,
    decimal Amount,
    string RawType = "");

/// <param name="Problems">Lines that looked like data (they start with a date) but couldn't be understood.</param>
public record NylParseResult(IReadOnlyList<NylCsvRow> Rows, IReadOnlyList<string> Problems);

public record ParseNylCsvRequest(string FilePath) : IRequest<NylParseResult>;

public class ParseNylCsvHandler : IRequestHandler<ParseNylCsvRequest, NylParseResult>
{
    public async Task<NylParseResult> Handle(ParseNylCsvRequest request, CancellationToken cancellationToken)
    {
        var text = await File.ReadAllTextAsync(request.FilePath, cancellationToken);
        return NylCsvParser.Parse(text);
    }
}

/// <summary>
/// NYL's export pads every line with leading tabs, puts spaces after the commas, and mashes the fund name, ticker and
/// account number into one field, so it isn't handled by the generic column DSL. Columns are found
/// by header name. Lines before the header, and lines after it that don't start with a date, are ignored.
/// </summary>
public static class NylCsvParser
{
    private const string DateFormat = "MM/dd/yyyy";

    // "NYLIM Growth Etf Allocation Fund A MOEAX | Acct#: ****1111"
    private static readonly Regex FundField = new(
        @"^(?<name>.*?)\s+(?<ticker>\S+)\s*\|\s*Acct#:\s*\**(?<acct>[A-Za-z0-9]+)$", RegexOptions.Compiled);

    // "INCOME REINVEST 0.24404" -> type + rate
    private static readonly Regex TypeField = new(@"^(?<type>.*?)(?:\s+(?<rate>\d*\.\d+))?$", RegexOptions.Compiled);

    private static readonly string[] Headers =
        ["Trade Date", "Fund & Account", "Transaction Type", "Shares", "NAV", "Amount"];

    public static NylParseResult Parse(string text)
    {
        var rows = new List<NylCsvRow>();
        var problems = new List<string>();

        // TrimWhitespace strips the padding tabs and the spaces after commas. Rows are counted by hand because blank
        // lines are skipped, so "row" is the Nth non-blank line.
        var options = new CsvReaderOptions
        {
            Separator = ',',
            HasHeader = false,
            SkipEmptyLines = true,
            TrimWhitespace = true,
            FormatProvider = CultureInfo.InvariantCulture,
        };
        using var csv = CsvReader.FromText(text, options);
        var rowNumber = 0;

        // Column name -> position, taken from the header row so a reordered or widened export still reads correctly
        Dictionary<string, int>? columns = null;

        while (csv.Read())
        {
            rowNumber++;
            var fields = Enumerable.Range(0, csv.FieldCount).Select(csv.GetString).ToList();

            if (columns is null)
            {
                // Anything before the header (preamble, stray sheets) is ignored
                columns = FindColumns(fields);
                continue;
            }

            if (!DateOnly.TryParseExact(Field(fields, columns, "Trade Date"), DateFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date))
                continue;

            var fundText = Field(fields, columns, "Fund & Account");
            var fund = FundField.Match(fundText);
            if (!fund.Success)
            {
                problems.Add($"Row {rowNumber}: couldn't find a ticker and 'Acct#' in '{fundText}'.");
                continue;
            }

            if (!TryDecimal(Field(fields, columns, "Shares"), out var shares) ||
                !TryDecimal(Field(fields, columns, "NAV"), out var nav) ||
                !TryDecimal(Field(fields, columns, "Amount"), out var amount))
            {
                problems.Add($"Row {rowNumber}: shares, NAV or amount is not a number.");
                continue;
            }

            var type = TypeField.Match(Field(fields, columns, "Transaction Type"));
            decimal? rate = type.Groups["rate"].Success
                ? decimal.Parse(type.Groups["rate"].Value, CultureInfo.InvariantCulture)
                : null;

            rows.Add(new NylCsvRow(rowNumber, date, fund.Groups["name"].Value.Trim(), fund.Groups["ticker"].Value,
                fund.Groups["acct"].Value, type.Groups["type"].Value.Trim(), rate, shares, nav, amount, Field(fields, columns, "Transaction Type")));
        }

        if (columns is null)
            throw new InvalidDataException(
                $"This doesn't look like a NYL history export: no header row with the columns {string.Join(", ", Headers)}.");

        return new NylParseResult(rows, problems);
    }

    /// <summary>The position of each expected column if <paramref name="fields"/> is the header row, else null.</summary>
    private static Dictionary<string, int>? FindColumns(List<string> fields)
    {
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in Headers)
        {
            var index = fields.FindIndex(f => string.Equals(f, header, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return null;
            columns[header] = index;
        }

        return columns;
    }

    private static string Field(List<string> fields, Dictionary<string, int> columns, string header) =>
        columns[header] < fields.Count ? fields[columns[header]] : "";

    private static bool TryDecimal(string s, out decimal value) =>
        decimal.TryParse(s, NumberStyles.Number | NumberStyles.AllowParentheses, CultureInfo.InvariantCulture,
            out value);
}
