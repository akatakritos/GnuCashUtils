using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GnuCashUtils.Core;
using Serilog;

namespace GnuCashUtils.Rules;

/// <summary>
/// A snapshot of rules.yml. When the file could not be loaded (malformed, or has errors) the rules are the last good
/// set and <see cref="Problems"/> explains why the new content was rejected.
/// </summary>
public sealed record LoadedRules(
    IReadOnlyList<Rule> Rules,
    CompiledRules Compiled,
    IReadOnlyList<RuleProblem> Problems)
{
    public static readonly LoadedRules None = new([], CompiledRules.Empty, []);

    public bool HasErrors => Problems.Any(p => p.Severity == ProblemSeverity.Error);
}

public interface IRulesService
{
    /// <summary>The rules as of the last <see cref="Reload"/>.</summary>
    LoadedRules CurrentRules { get; }

    /// <summary>Re-reads rules.yml. A bad file keeps the last good rules and reports the problems.</summary>
    LoadedRules Reload();
}

/// <summary>
/// Owns rules.yml (next to config.yml). The app writes the file, so there is no file watching: <see cref="Reload"/>
/// re-reads it (the categorizer does this at the start of each run). Never throws on bad content.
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

    /// <summary>Loads and validates a rules file. Never throws.</summary>
    public static LoadedRules Load(string path, AppConfig config, LoadedRules lastGood)
    {
        string yaml;
        try
        {
            if (!File.Exists(path)) return LoadedRules.None;
            yaml = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Rejected(lastGood, [RuleProblem.Error(null, $"Could not read {path}: {ex.Message}")], path);
        }

        var parsed = RuleYaml.Parse(yaml);
        var problems = new List<RuleProblem>(parsed.Problems);
        if (!parsed.HasErrors)
            problems.AddRange(RuleValidator.Validate(parsed.Rules, config.Banks.Select(b => b.Name).ToList()));

        if (problems.Any(p => p.Severity == ProblemSeverity.Error))
            return Rejected(lastGood, problems, path);

        foreach (var warning in problems) _log.Warning("{Path}: {Problem}", path, warning.ToString());

        try
        {
            return new LoadedRules(parsed.Rules, CompiledRules.Compile(parsed.Rules), problems);
        }
        catch (Exception ex)
        {
            return Rejected(lastGood, [RuleProblem.Error(null, $"Could not compile rules: {ex.Message}")], path);
        }
    }

    private static LoadedRules Rejected(LoadedRules lastGood, IReadOnlyList<RuleProblem> problems, string path)
    {
        foreach (var problem in problems) _log.Error("{Path}: {Problem}", path, problem.ToString());
        return lastGood with { Problems = problems };
    }
}
