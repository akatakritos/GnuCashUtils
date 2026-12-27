using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GnuCashUtils.Rules;

/// <summary>
/// One categorization rule. Every condition that is set must hold (they are ANDed), and the first matching rule wins.
/// This is also the shape of an entry in rules.yml, which the rules editor reads and writes.
/// </summary>
public sealed class Rule
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    public string Name { get; set; } = "";

    /// <summary>Case-insensitive regex, not anchored ("QT" matches "THE QT STORE"). Empty means any description.</summary>
    public string? Description
    {
        get => _description;
        set
        {
            _description = value;
            _regex = null;
        }
    }

    private string? _description;

    /// <summary>Smallest amount, inclusive. Amounts are normalized: positive is money spent, negative is money received.</summary>
    public decimal? MinAmount { get; set; }

    /// <summary>Largest amount, inclusive.</summary>
    public decimal? MaxAmount { get; set; }

    /// <summary>Only rows from this bank (a name from config.yml). Empty means any bank.</summary>
    public string? Bank { get; set; }

    /// <summary>Full account name the row is filed under.</summary>
    public string Account { get; set; } = "";

    /// <summary>Optional replacement for the row's description.</summary>
    public string? NewDescription { get; set; }

    // Built on first use and reused for every row. Not part of the file.
    private Regex? _regex;

    /// <summary>True when every condition set on this rule holds for the row. A rule with a bad regex never matches.</summary>
    public bool Matches(string description, decimal amount, string? bank)
    {
        if (!string.IsNullOrEmpty(Bank) && !string.Equals(Bank, bank, StringComparison.OrdinalIgnoreCase)) return false;
        if (MinAmount is { } min && amount < min) return false;
        if (MaxAmount is { } max && amount > max) return false;
        if (string.IsNullOrEmpty(Description)) return true;

        try
        {
            _regex ??= new Regex(Description, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);
            return _regex.IsMatch(description);
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>Everything wrong with this rule, as plain messages. Empty when it is fine.</summary>
    public IEnumerable<string> Validate(IReadOnlyCollection<string> knownBanks)
    {
        if (string.IsNullOrWhiteSpace(Name)) yield return "needs a name";

        if (string.IsNullOrEmpty(Description) && MinAmount is null && MaxAmount is null && string.IsNullOrEmpty(Bank))
            yield return "needs at least one condition (description, amount or bank), otherwise it matches every row";

        if (!string.IsNullOrEmpty(Description))
        {
            string? error = null;
            try
            {
                _ = new Regex(Description, RegexOptions.None, MatchTimeout);
            }
            catch (ArgumentException ex)
            {
                error = ex.Message;
            }

            if (error is not null) yield return $"description '{Description}' is not a valid regex: {error}";
        }

        if (MinAmount is { } min && MaxAmount is { } max && min > max)
            yield return $"min amount {min} is more than max amount {max}";

        if (!string.IsNullOrEmpty(Bank) && !knownBanks.Contains(Bank, StringComparer.OrdinalIgnoreCase))
            yield return $"unknown bank '{Bank}' (not in config.yml banks)";

        if (string.IsNullOrWhiteSpace(Account)) yield return "needs an account";
    }
}
