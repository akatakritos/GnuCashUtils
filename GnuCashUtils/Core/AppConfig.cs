using System.Collections.Generic;

namespace GnuCashUtils.Core;

public class AppConfig
{
    public string Database { get; set; } = "";
    public List<BankConfig> Banks { get; set; } = [];
    public ApiConfig Api { get; set; } = new();
    public NylConfig Nyl { get; set; } = new();
}

/// <summary>
/// Settings for importing New York Life fund CSVs. One file can cover several NYL accounts: each row is matched to a
/// child of <see cref="Parent"/> whose Account Code ends with the row's account number, then to that account's fund
/// by ticker.
/// </summary>
public class NylConfig
{
    /// <summary>Full name of the account whose children are the NYL accounts (e.g. one per IRA/SEP).</summary>
    public string Parent { get; set; } = "Assets:Current Assets:NY Life";

    /// <summary>
    /// The offset accounts for each NYL account, keyed by the account's name (the child of
    /// <see cref="Parent"/>, e.g. "Matt IRA"). Every account you import into needs an entry.
    /// </summary>
    public Dictionary<string, NylAccountConfig> Accounts { get; set; } = new();

}

/// <summary>
/// Which account sits on the other side of each kind of purchase, as full GnuCash account names. All four are required
/// so nothing is guessed; point two of them at the same account if they share one.
/// </summary>
public class NylAccountConfig
{
    /// <summary>INCOME REINVEST rows: reinvested dividends.</summary>
    public string Dividends { get; set; } = "";

    /// <summary>Contribution and automatic purchase rows: where the money comes from (income, or a cash/suspense account).</summary>
    public string Purchases { get; set; } = "";

    /// <summary>CAP GAIN REIN rows.</summary>
    public string LongTermCapGains { get; set; } = "";

    /// <summary>STCG REIN rows.</summary>
    public string ShortTermCapGains { get; set; } = "";
}


public class ApiConfig
{
    public TiingoConfig Tiingo { get; set; } = new();
}

public class TiingoConfig
{
    public string ApiKey { get; set; } = "";
}

public class BankConfig
{
    public string Name { get; set; } = "";
    public string Match { get; set; } = "";
    public int Skip { get; set; }
    public string Headers { get; set; } = "";
    public string Account { get; set; } = "";
    public SignConvention SignConvention { get; set; }
}

/// <summary>
/// Indicates how to understand transaction amounts in the context of the bank account
/// </summary>
public enum SignConvention
{
    /// <summary>
    /// This bank's CSV export treats positive numbers as debits
    /// </summary>
    Debit,
    
    /// <summary>
    /// This bank's CSV export treats positive numbers as credits
    /// </summary>
    Credit
}
