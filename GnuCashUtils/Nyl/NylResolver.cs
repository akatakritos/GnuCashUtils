using System;
using System.Collections.Generic;
using System.Linq;
using GnuCashUtils.Core;

namespace GnuCashUtils.Nyl;

/// <param name="NylAccount">The NY Life account (IRA, SEP...) the row belongs to, found from its Account Code.</param>
/// <param name="Fund">The fund account that receives the shares, or null when it couldn't be found.</param>
/// <param name="Offset">The account on the other side (income, contribution...), or null when no rule matched.</param>
/// <param name="Problems">Why <see cref="Fund"/> or <see cref="Offset"/> is missing. Empty when both resolved.</param>
public record NylResolution(Account? NylAccount, Account? Fund, Account? Offset, string Description, IReadOnlyList<string> Problems);

/// <summary>
/// Picks the GnuCash accounts for a NYL row. The NYL account is found from its Account Code; the fund account is its
/// child whose commodity ticker matches. The transaction type decides the kind of purchase (dividends, long/short-term cap gains, purchase)
/// and the chosen account's entry in config.yml names the offset for that kind. Anything that can't be resolved is
/// left null for the user to fix in the grid.
/// </summary>
public static class NylResolver
{
    public static NylResolution Resolve(NylCsvRow row, NylConfig config, IReadOnlyCollection<Account> accounts,
        IReadOnlyDictionary<string, string> tickerByAccountGuid)
    {
        var problems = new List<string>();
        // GnuCash doesn't forbid sibling accounts with the same name, so keep the first rather than throwing
        var byName = new Dictionary<string, Account>();
        foreach (var a in accounts)
            byName.TryAdd(a.FullName, a);

        var nylAccount = FindNylAccount(row, config, accounts, problems);

        Account? fund = null;
        if (nylAccount is not null)
        {
            var matches = nylAccount.Children
                .Where(c => tickerByAccountGuid.TryGetValue(c.Guid, out var t) &&
                            string.Equals(t, row.Ticker, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (matches.Count == 1) fund = matches[0];
            else if (matches.Count == 0) problems.Add($"No {row.Ticker} account under '{nylAccount.Name}'");
            else problems.Add($"{matches.Count} {row.Ticker} accounts under '{nylAccount.Name}'");
        }

        Account? offset = null;
        if (NylKinds.Classify(row.TransactionType) is not { } kind)
            problems.Add($"Unrecognised transaction type '{row.TransactionType}'");
        else if (nylAccount is not null)
        {
            var accountConfig = config.Accounts.FirstOrDefault(kv =>
                string.Equals(kv.Key, nylAccount.Name, StringComparison.OrdinalIgnoreCase)).Value;
            if (accountConfig is null)
                problems.Add($"'{nylAccount.Name}' has no entry in nyl.accounts in config.yml");
            else
            {
                var offsetName = OffsetName(accountConfig, kind);
                if (!byName.TryGetValue(offsetName, out offset))
                    problems.Add($"Offset account '{offsetName}' was not found in the book");
            }
        }

        // The description is whatever the file says (e.g. "INCOME REINVEST 0.24404"); it can be edited in the grid
        return new NylResolution(nylAccount, fund, offset, row.RawType.Length > 0 ? row.RawType : row.TransactionType, problems);
    }

    /// <summary>
    /// The child of nyl.parent whose Account Code ends with the digits from the file ("****4182" matches code
    /// "57004182"). NYL only gives the last four digits, so a suffix match is the best the file allows.
    /// </summary>
    private static Account? FindNylAccount(NylCsvRow row, NylConfig config, IReadOnlyCollection<Account> accounts,
        List<string> problems)
    {
        var matches = accounts
            .Where(a => a.Parent?.FullName == config.Parent && a.Code.Length > 0 &&
                        a.Code.EndsWith(row.AccountNumber, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count == 1) return matches[0];

        problems.Add(matches.Count == 0
            ? $"No account under '{config.Parent}' has an Account Code ending in {row.AccountNumber}"
            : $"{matches.Count} accounts under '{config.Parent}' have an Account Code ending in {row.AccountNumber}");
        return null;
    }

    private static string OffsetName(NylAccountConfig c, NylKind kind) => kind switch
    {
        NylKind.Dividends => c.Dividends,
        NylKind.Purchases => c.Purchases,
        NylKind.LongTermCapGains => c.LongTermCapGains,
        _ => c.ShortTermCapGains,
    };

}
