using System;
using System.Reactive.Linq;
using GnuCashUtils.Core;
using ReactiveUI.SourceGenerators;

namespace GnuCashUtils.Nyl;

public partial class NylRowViewModel : ViewModelBase
{
    public int Index { get; }
    public DateOnly Date { get; }
    public string Ticker { get; }
    public string AccountNumber { get; }

    /// <summary>The NY Life account found from the file's account number, or empty when none matched.</summary>
    public string NylAccountName { get; }
    public string TransactionType { get; }
    public decimal Shares { get; }
    public decimal Nav { get; }
    public decimal Amount { get; }

    /// <summary>What auto-resolution couldn't work out, for the tooltip. Empty when everything resolved.</summary>
    public string ProblemText { get; }

    private readonly ObservableAsPropertyHelper<string> _statusTip;

    /// <summary>
    /// Tooltip for the status icon: what failed to resolve while the row is invalid, then the original NYL row for
    /// reference once the user has fixed it.
    /// </summary>
    public string StatusTip => _statusTip.Value;

    [Reactive] public partial string Description { get; set; }
    [Reactive] public partial Account? FundAccount { get; set; }
    [Reactive] public partial Account? OffsetAccount { get; set; }

    private readonly ObservableAsPropertyHelper<bool> _isValid;
    public bool IsValid => _isValid.Value;

    private readonly ObservableAsPropertyHelper<string> _statusIcon;
    public string StatusIcon => _statusIcon.Value;

    public NylRowViewModel(int index, NylCsvRow csv, NylResolution resolution)
    {
        Index = index;
        Date = csv.Date;
        Ticker = csv.Ticker;
        AccountNumber = csv.AccountNumber;
        NylAccountName = resolution.NylAccount?.Name ?? "";
        TransactionType = csv.Rate is { } rate ? $"{csv.TransactionType} {rate}" : csv.TransactionType;
        Shares = csv.Shares;
        Nav = csv.Nav;
        Amount = csv.Amount;
        ProblemText = string.Join("\n", resolution.Problems);

        Description = resolution.Description;
        FundAccount = resolution.Fund;
        OffsetAccount = resolution.Offset;

        _isValid = this.WhenAnyValue(x => x.FundAccount, x => x.OffsetAccount,
                (fund, offset) => fund is not null && offset is not null)
            .ToProperty(this, x => x.IsValid);

        var source = $"{AccountNumber} {Ticker} {TransactionType}";
        _statusTip = this.WhenAnyValue(x => x.IsValid)
            .Select(valid => valid || ProblemText.Length == 0 ? source : ProblemText)
            .ToProperty(this, x => x.StatusTip);

        _statusIcon = this.WhenAnyValue(x => x.IsValid)
            .Select(valid => valid ? "✅" : "❌")
            .ToProperty(this, x => x.StatusIcon);
    }

    public NylTransaction ToTransaction() =>
        new(Date, Description, FundAccount!, OffsetAccount!, Shares, Nav, Amount);
}
