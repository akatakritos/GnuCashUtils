using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GnuCashUtils.Core;
using Serilog;

namespace GnuCashUtils.Rules;

/// <summary>
/// The rules from rules.yml. When the file could not be loaded the rules are the last good set and
/// <see cref="Problems"/> says why the new content was rejected.
/// </summary>
public sealed record LoadedRules(IReadOnlyList<Rule> Rules, IReadOnlyList<string> Problems)
{
    public static readonly LoadedRules None = new([], []);

    public bool HasProblems => Problems.Count > 0;

    /// <summary>The first rule that matches the row, or null. Amount is normalized: positive is money spent.</summary>
    public Rule? Match(string description, decimal amount, string? bank) =>
        Rules.FirstOrDefault(r => r.Matches(description, amount, bank));
}

public interface IRulesService
{
    /// <summary>The rules as of the last <see cref="Reload"/>.</summary>
    LoadedRules CurrentRules { get; }

    /// <summary>Re-reads rules.yml. A bad file keeps the last good rules and reports the problems.</summary>
    LoadedRules Reload();
}

/// <summary>
/// Owns rules.yml (next to config.yml). The app writes the file, so nothing watches it: <see cref="Reload"/> re-reads
/// it, and the categorizer calls that at the start of each run. Never throws on bad content.
/// </summary>
public sealed class RulesService : IRulesService
{
    private static readonly ILogger _log = Log.ForContext<RulesService>();

    public const string FileName = "rules.yml";

    private readonly string _path;
    private readonly IConfigService _config;

    public LoadedRules CurrentRules { get; private set; }

    public static string DefaultPath() => Path.Combine(ConfigService.ResolveConfigDir(), FileName);

    public RulesService(IConfigService config, string? path = null)
    {
        _config = config;
        _path = path ?? DefaultPath();
        CurrentRules = Load(_path, config.CurrentConfig, LoadedRules.None);
    }

    public LoadedRules Reload() => CurrentRules = Load(_path, _config.CurrentConfig, CurrentRules);

    /// <summary>Loads and validates a rules file. A missing file means no rules. Never throws.</summary>
    public static LoadedRules Load(string path, AppConfig config, LoadedRules lastGood)
    {
        List<Rule> rules;
        try
        {
            if (!File.Exists(path)) return LoadedRules.None;
            rules = RuleYaml.Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is RulesFileException or IOException or UnauthorizedAccessException)
        {
            return Rejected(lastGood, [ex.Message]);
        }

        var problems = Validate(rules, config.Banks.Select(b => b.Name).ToList());
        return problems.Count > 0 ? Rejected(lastGood, problems) : new LoadedRules(rules, []);
    }

    /// <summary>Every problem across the rules (including duplicate names), each prefixed with the rule it is about.</summary>
    public static List<string> Validate(IReadOnlyList<Rule> rules, IReadOnlyCollection<string> knownBanks)
    {
        var problems = new List<string>();
        foreach (var dup in rules.Where(r => r.Name.Length > 0).GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            problems.Add($"rule '{dup.First().Name}': the name is used by {dup.Count()} rules");

        for (var i = 0; i < rules.Count; i++)
        {
            var label = string.IsNullOrWhiteSpace(rules[i].Name) ? $"rule #{i + 1}" : $"rule '{rules[i].Name}'";
            problems.AddRange(rules[i].Validate(knownBanks).Select(m => $"{label}: {m}"));
        }

        return problems;
    }

    private static LoadedRules Rejected(LoadedRules lastGood, IReadOnlyList<string> problems)
    {
        foreach (var problem in problems) _log.Error("rules.yml: {Problem}", problem);
        return lastGood with { Problems = problems };
    }
}
