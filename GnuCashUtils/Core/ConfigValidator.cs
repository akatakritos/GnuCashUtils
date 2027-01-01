using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GnuCashUtils.Categorization;

namespace GnuCashUtils.Core;

/// <summary>config.yml is unusable. <see cref="Exception.Message"/> lists every problem found.</summary>
public sealed class InvalidConfigException(IReadOnlyList<string> problems)
    : Exception("config.yml is not valid:\n" + string.Join("\n", problems.Select(p => "  - " + p)))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>
/// Checks config.yml at startup. Anything <see cref="Validate"/> reports is fatal. Problems that only switch off a
/// feature (like <see cref="TiingoKeyProblem"/>) are reported separately so the app can still run.
/// </summary>
public static class ConfigValidator
{
    /// <summary>The key in config.yml.example. Anyone who copied the example and never edited it has this.</summary>
    public const string PlaceholderTiingoKey = "get_your_own_key";

    /// <summary>Everything wrong with the config that stops the app from running. Empty when it is fine.</summary>
    public static IReadOnlyList<string> Validate(AppConfig config)
    {
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(config.Database))
            problems.Add("No database configured. Set 'database' in config.yml.");
        else if (!File.Exists(config.Database))
            problems.Add($"Database file not found: {config.Database}");
        else if (DatabaseFormatProblem(config.Database) is { } formatProblem)
            problems.Add(formatProblem);

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < config.Banks.Count; i++)
        {
            var bank = config.Banks[i];
            var label = string.IsNullOrWhiteSpace(bank.Name) ? $"bank #{i + 1}" : $"bank '{bank.Name}'";

            if (string.IsNullOrWhiteSpace(bank.Name))
                problems.Add($"{label} has no name.");
            else if (!names.Add(bank.Name))
                problems.Add($"{label} is defined more than once.");

            ValidateMatch(bank, label, problems);
            ValidateHeaders(bank, label, problems);

            if (bank.Skip < 0)
                problems.Add($"{label}: skip cannot be negative.");
            if (string.IsNullOrWhiteSpace(bank.Account))
                problems.Add($"{label}: account is required.");
        }

        ValidateNyl(config.Nyl, problems);

        return problems;
    }

    private static void ValidateNyl(NylConfig nyl, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(nyl.Parent))
            problems.Add("nyl: parent is required.");

        for (var i = 0; i < nyl.Rules.Count; i++)
        {
            var rule = nyl.Rules[i];
            var label = $"nyl rule #{i + 1}";
            if (string.IsNullOrWhiteSpace(rule.Match))
                problems.Add($"{label}: match is required.");
            else
                try
                {
                    _ = new Regex(rule.Match);
                }
                catch (ArgumentException ex)
                {
                    problems.Add($"{label}: match is not a valid regular expression ({ex.Message}).");
                }

            if (string.IsNullOrWhiteSpace(rule.Offset))
                problems.Add($"{label}: offset is required.");
        }
    }

    /// <summary>Throws <see cref="InvalidConfigException"/> when <see cref="Validate"/> finds anything.</summary>
    public static void EnsureValid(AppConfig config)
    {
        var problems = Validate(config);
        if (problems.Count > 0) throw new InvalidConfigException(problems);
    }

    /// <summary>Why quotes can't be fetched from Tiingo, or null when the key looks usable.</summary>
    public static string? TiingoKeyProblem(AppConfig config)
    {
        var key = config.Api.Tiingo.ApiKey;
        if (string.IsNullOrWhiteSpace(key))
            return "No Tiingo API key. Set api.tiingo.api_key in config.yml.";
        if (key.Trim() == PlaceholderTiingoKey)
            return "The Tiingo API key in config.yml is still the placeholder. Set api.tiingo.api_key to your own key.";
        return null;
    }

    private static readonly byte[] SqliteMagic = "SQLite format 3\0"u8.ToArray();

    /// <summary>
    /// Why the file isn't a SQLite GnuCash book, or null when it looks like one. Only the file header is read, so this
    /// never opens (or locks) the database.
    /// </summary>
    private static string? DatabaseFormatProblem(string path)
    {
        var header = new byte[SqliteMagic.Length];
        int read;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Database file could not be read: {path} ({ex.Message})";
        }

        if (read == header.Length && header.AsSpan().SequenceEqual(SqliteMagic))
            return null;

        // GnuCash's XML books are either gzip-compressed (the default) or plain XML, optionally with a UTF-8 BOM
        var isGzip = read >= 2 && header[0] == 0x1F && header[1] == 0x8B;
        var isXml = read >= 1 && (header[0] == '<' || (read >= 4 && header[0] == 0xEF && header[1] == 0xBB && header[2] == 0xBF && header[3] == '<'));
        if (isGzip || isXml)
            return $"Database file is a GnuCash XML file, not a SQLite file: {path}. " +
                   "In GnuCash, use File > Save As... and choose the 'sqlite3' data format, then point 'database' at the new file.";

        return $"Database file is not a SQLite file: {path}. 'database' must point to a GnuCash book saved in the 'sqlite3' format.";
    }

    private static void ValidateMatch(BankConfig bank, string label, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(bank.Match))
        {
            problems.Add($"{label}: match is required.");
            return;
        }

        try
        {
            _ = new Regex(bank.Match);
        }
        catch (ArgumentException ex)
        {
            problems.Add($"{label}: match is not a valid regular expression ({ex.Message}).");
        }
    }

    private static void ValidateHeaders(BankConfig bank, string label, List<string> problems)
    {
        var mapping = ParseCsvHandler.ParseHeadersDsl(bank.Headers ?? "");
        var missing = new List<string>();
        if (mapping.DateColumnIndex < 0) missing.Add("{date}");
        if (mapping.DescriptionColumnIndex < 0) missing.Add("{description}");
        if (mapping.AmountColumnIndex < 0) missing.Add("{amount}");
        if (missing.Count > 0)
            problems.Add($"{label}: headers must include {string.Join(", ", missing)}.");

        if (mapping.DateColumnIndex >= 0 && !IsUsableDateFormat(mapping.DateFormat))
            problems.Add($"{label}: date format '{mapping.DateFormat}' in headers is not a valid date format (e.g. {{date:MM/dd/yyyy}}).");
    }

    /// <summary>True when a date can be written in the format and read back, which is what CSV parsing needs.</summary>
    private static bool IsUsableDateFormat(string format)
    {
        try
        {
            var sample = new DateOnly(2000, 1, 2).ToString(format, CultureInfo.InvariantCulture);
            DateOnly.ParseExact(sample, format, CultureInfo.InvariantCulture);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
