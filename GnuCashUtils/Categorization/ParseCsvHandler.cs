using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CsvHelper;
using GnuCashUtils.Core;
using MediatR;

namespace GnuCashUtils.Categorization;

public record CsvRow(DateOnly Date, string Description, decimal Amount);

public record ParseCsvRequest(string FilePath, BankConfig Config) : IRequest<List<CsvRow>>;

public class ParseCsvHandler : IRequestHandler<ParseCsvRequest, List<CsvRow>>
{
    public async Task<List<CsvRow>> Handle(ParseCsvRequest request, CancellationToken cancellationToken)
    {
        var mapping = ParseHeadersDsl(request.Config.Headers);
        var rows = new List<CsvRow>();

        var csvOptions = new CsvReaderOptions
        {
            Separator = ',',
            HasHeader = false,
            SkipEmptyLines = false,
            TrimWhitespace = false,
            FormatProvider = CultureInfo.InvariantCulture,
        };
        await using var csv = CsvReader.FromFile(request.FilePath, csvOptions);

        for (int i = 0; i < request.Config.Skip; i++)
            await csv.ReadAsync(cancellationToken);

        while (await csv.ReadAsync(cancellationToken))
        {
            var dateStr = GetFieldOrEmpty(csv, mapping.DateColumnIndex);
            var descStr = GetFieldOrEmpty(csv, mapping.DescriptionColumnIndex);
            var amtStr = GetFieldOrEmpty(csv, mapping.AmountColumnIndex);

            if (string.IsNullOrWhiteSpace(dateStr) && string.IsNullOrWhiteSpace(descStr))
                continue;

            var date = DateOnly.ParseExact(dateStr, mapping.DateFormat, CultureInfo.InvariantCulture);
            var amount = decimal.Parse(amtStr, NumberStyles.Any, CultureInfo.InvariantCulture);

            rows.Add(new CsvRow(date, descStr, amount));
        }

        return rows;
    }

    private static string GetFieldOrEmpty(CsvReader csv, int index) =>
        index >= 0 && index < csv.FieldCount ? csv.GetString(index) : "";

    internal record ColumnMapping(int DateColumnIndex, string DateFormat, int DescriptionColumnIndex, int AmountColumnIndex);

    internal static ColumnMapping ParseHeadersDsl(string headersDsl)
    {
        var parts = headersDsl.Split(',');
        int dateIndex = -1, descIndex = -1, amtIndex = -1;
        string dateFormat = "MM/dd/yyyy";

        for (int i = 0; i < parts.Length; i++)
        {
            var token = parts[i].Trim();
            if (token.StartsWith("{date:") && token.EndsWith("}"))
            {
                dateIndex = i;
                dateFormat = token[6..^1];
            }
            else if (token == "{date}")
            {
                dateIndex = i;
            }
            else if (token == "{description}")
            {
                descIndex = i;
            }
            else if (token == "{amount}")
            {
                amtIndex = i;
            }
        }

        return new ColumnMapping(dateIndex, dateFormat, descIndex, amtIndex);
    }
}