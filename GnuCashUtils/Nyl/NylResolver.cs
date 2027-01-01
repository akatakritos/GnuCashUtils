using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using GnuCashUtils.Core;

namespace GnuCashUtils.Nyl;

/// <param name="Fund">The fund account that receives the shares, or null when it couldn't be found.</param>
/// <param name="Offset">The account on the other side (income, contribution...), or null when no rule matched.</param>
/// <param name="Problems">Why <see cref="Fund"/> or <see cref="Offset"/> is missing. Empty when both resolved.</param>
public record NylResolution(Account? Fund, Account? Offset, string Description, IReadOnlyList<string> Problems);

/// <summary>
/// Picks the GnuCash accounts for a NYL row. The fund account is the child of the chosen NYL account whose commodity
/// ticker matches; the offset comes from the first config rule matching the
/// transaction type. Anything that can't be resolved is left null for the user to fix in the grid.
/// </summary>
public static class NylResolver
{
    public static NylResolution Resolve(NylCsvRow row, NylConfig config, Account? nylAccount,
        IReadOnlyCollection<Account> accounts,
        IReadOnlyDictionary<string, string> tickerByAccountGuid)
    {
        var problems = new List<string>();
        // GnuCash doesn't forbid sibling accounts with the same name, so keep the first rather than throwing
        var byName = new Dictionary<string, Account>();
        foreach (var a in accounts)
            byName.TryAdd(a.FullName, a);

        Account? fund = null;
        if (nylAccount is null)
            problems.Add("Select the NYL account");
        else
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
        var description = row.TransactionType;
        var rule = config.Rules.FirstOrDefault(r => Regex.IsMatch(row.TransactionType, r.Match, RegexOptions.IgnoreCase));
        if (rule is null)
            problems.Add($"No rule matches transaction type '{row.TransactionType}'");
        else
        {
            if (!byName.TryGetValue(rule.Offset, out offset))
                problems.Add($"Offset account '{rule.Offset}' was not found in the book");
            if (!string.IsNullOrWhiteSpace(rule.Description))
                description = Describe(rule.Description, row);
        }

        return new NylResolution(fund, offset, description, problems);
    }

    private static string Describe(string template, NylCsvRow row) =>
        Regex.Replace(
            template
                .Replace("{year}", row.Date.Year.ToString(CultureInfo.InvariantCulture))
                .Replace("{rate}", row.Rate?.ToString(CultureInfo.InvariantCulture) ?? ""),
            @"\s+", " ").Trim();
}
