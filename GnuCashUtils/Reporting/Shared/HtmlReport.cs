using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using HandlebarsDotNet;

namespace GnuCashUtils.Reporting.Shared;

/// <summary>Turns a page model into an HTML file with a Handlebars template, and opens it in the browser.</summary>
public static class HtmlReport
{
    public static string Render(string templateName, object page)
    {
        var template = Handlebars.Compile(File.ReadAllText(TemplateResolver.Resolve(templateName)));
        return template(page);
    }

    /// <returns>The path of the file that was opened.</returns>
    public static string Open(string filePrefix, string templateName, object page)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"{filePrefix}_{Guid.NewGuid():N}.html");
        File.WriteAllText(tempFile, Render(templateName, page));
        Process.Start(new ProcessStartInfo(tempFile) { UseShellExecute = true });
        return tempFile;
    }
}

/// <summary>Formatting shared by the report pages. Always US dollars, like the other reports.</summary>
public static class ReportFormat
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    public static string Money(decimal value, int decimals = 2) => value.ToString($"C{decimals}", Us);

    /// <summary>"2026" for a whole year, "March 2026" for a whole month, otherwise "Mar 5, 2026 – Apr 2, 2026".</summary>
    public static string Period(DateOnly from, DateOnly to)
    {
        if (from.Month == 1 && from.Day == 1 && to.Month == 12 && to.Day == 31 && from.Year == to.Year)
            return from.Year.ToString(Us);
        if (from.Day == 1 && from.Year == to.Year && from.Month == to.Month && to.Day == DateTime.DaysInMonth(to.Year, to.Month))
            return from.ToString("MMMM yyyy", Us);
        return $"{from.ToString("MMM d, yyyy", Us)} \u2013 {to.ToString("MMM d, yyyy", Us)}";
    }
}

/// <summary>Short display names for accounts, with the tree collapsed to categories when asked.</summary>
public static class AccountNames
{
    /// <summary>
    /// Maps each full account name to the name to show. With <paramref name="byCategory"/> sub-accounts are folded into
    /// their category: "Expenses:Food:Groceries" becomes "Expenses:Food". When every name starts with the same
    /// top-level account (e.g. "Expenses") that prefix is dropped, leaving "Food".
    /// </summary>
    public static System.Collections.Generic.Dictionary<string, string> Labels(
        System.Collections.Generic.IEnumerable<string> fullNames, bool byCategory)
    {
        var mapped = fullNames.Distinct().ToDictionary(n => n, n => byCategory ? FirstSegments(n, 2) : n);

        var parts = mapped.Values.Distinct().Select(v => v.Split(':')).ToList();
        var sharedRoot = parts.Count > 0
                         && parts.All(p => p.Length > 1)
                         && parts.Select(p => p[0]).Distinct().Count() == 1;
        if (!sharedRoot) return mapped;

        return mapped.ToDictionary(kv => kv.Key, kv => kv.Value[(kv.Value.IndexOf(':') + 1)..]);
    }

    private static string FirstSegments(string fullName, int count) =>
        string.Join(':', fullName.Split(':').Take(count));
}
