using System.Collections.Generic;

namespace GnuCashUtils.Core;

public class AppConfig
{
    public string Database { get; set; } = "";
    public List<BankConfig> Banks { get; set; } = [];

    /// <summary>
    /// Rules used to live under a <c>rules:</c> key here. They moved to rules.yml; this only exists so a leftover
    /// key is accepted (and warned about) instead of failing to parse.
    /// </summary>
    [YamlDotNet.Serialization.YamlMember(Alias = "rules")]
    public object? LegacyRules { get; set; }

    public ApiConfig Api { get; set; } = new();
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
