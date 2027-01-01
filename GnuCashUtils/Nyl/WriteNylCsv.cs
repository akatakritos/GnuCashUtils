using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CsvHelper;
using GnuCashUtils.Core;
using MediatR;
using Serilog;

namespace GnuCashUtils.Nyl;

/// <summary>A reviewed, fully resolved purchase ready to be written.</summary>
public record NylTransaction(
    DateOnly Date,
    string Description,
    Account Fund,
    Account Offset,
    decimal Shares,
    decimal Nav,
    decimal Amount);

public record WriteNylCsv(string OutputPath, IReadOnlyList<NylTransaction> Transactions) : IRequest;

/// <summary>
/// Writes the same GnuCash transaction-CSV layout as the bank import, but the fund split carries shares as its amount
/// and dollars as its value (action "Buy"), with the dollar offset on the other side.
/// </summary>
public class WriteNylCsvHandler : IRequestHandler<WriteNylCsv>
{
    private static readonly ILogger _log = Log.ForContext<WriteNylCsvHandler>();

    public async Task Handle(WriteNylCsv request, CancellationToken cancellationToken)
    {
        var csvOptions = new CsvWriterOptions
        {
            Quoting = CsvQuoting.Always,
            NewLine = "\r\n",
            FormatProvider = CultureInfo.InvariantCulture,
        };

        await using var writer = new StreamWriter(request.OutputPath);
        await using var csv = CsvWriter.Create(writer, csvOptions);

        foreach (var header in new[]
                 {
                     "Date", "Transaction ID", "Number", "Description", "Notes", "Commodity/Currency", "Void Reason",
                     "Action", "Memo", "Full Account Name", "Account Name", "Amount With Sym", "Amount Num.",
                     "Value With Sym", "Value Num.", "Reconcile", "Reconcile Date", "Rate/Price"
                 })
            csv.WriteField(header);
        await csv.EndRecordAsync(cancellationToken);

        foreach (var t in request.Transactions)
        {
            var id = Guid.NewGuid().ToString("N");
            var action = t.Shares < 0 ? "Sell" : "Buy";

            await WriteSplit(csv, t, id, action, t.Fund, t.Shares, t.Amount, "c", t.Nav.ToString("0.0000###", CultureInfo.InvariantCulture), cancellationToken);
            await WriteSplit(csv, t, id, "", t.Offset, -t.Amount, -t.Amount, "n", "1.0000", cancellationToken);
        }

        _log.Information("Saved {Count} NYL transactions to {OutputPath}", request.Transactions.Count, request.OutputPath);
    }

    private static async Task WriteSplit(CsvWriter csv, NylTransaction t, string id, string action, Account account,
        decimal amount, decimal value, string reconcile, string price, CancellationToken ct)
    {
        var inv = CultureInfo.InvariantCulture;
        csv.WriteField(t.Date.ToString("yyyy-MM-dd", inv));
        csv.WriteField(id);
        csv.WriteField("");
        csv.WriteField(t.Description);
        csv.WriteField("");
        csv.WriteField("CURRENCY::USD");
        csv.WriteField("");
        csv.WriteField(action);
        csv.WriteField("");
        csv.WriteField(account.FullName);
        csv.WriteField(account.Name);
        csv.WriteField(amount.ToString(inv));
        csv.WriteField(amount.ToString(inv));
        csv.WriteField(value.ToString("$#,##0.00;-$#,##0.00", inv));
        csv.WriteField(value.ToString(inv));
        csv.WriteField(reconcile);
        csv.WriteField("");
        csv.WriteField(price);
        await csv.EndRecordAsync(ct);
    }
}
