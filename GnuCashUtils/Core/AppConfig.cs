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
/// Settings for importing New York Life fund CSVs. Each file is for one NYL account, picked from a dropdown of the
/// children of <see cref="Parent"/>; the funds in the file are matched to that account's children by ticker.
/// </summary>
public class NylConfig
{
    /// <summary>Full name of the account whose children are the NYL accounts (e.g. one per IRA/SEP).</summary>
    public string Parent { get; set; } = "Assets:Current Assets:NY Life";

    /// <summary>Checked in order; the first rule whose <see cref="NylRuleConfig.Match"/> hits the Transaction Type wins.</summary>
    public List<NylRuleConfig> Rules { get; set; } = [];
}

public class NylRuleConfig
{
    /// <summary>Case-insensitive regex tested against the Transaction Type column (rate suffix removed).</summary>
    public string Match { get; set; } = "";

    /// <summary>Full name of the account on the other side of the purchase (income, contribution source...).</summary>
    public string Offset { get; set; } = "";

    /// <summary>Transaction description. <c>{rate}</c> and <c>{year}</c> are replaced. Defaults to the Transaction Type text.</summary>
    public string Description { get; set; } = "";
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
