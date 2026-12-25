using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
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
    IObservable<LoadedRules> Rules { get; }
    LoadedRules CurrentRules { get; }
}

/// <summary>
/// Owns rules.yml (next to config.yml) and reloads it when it changes on disk. Never throws on bad content.
/// </summary>
public sealed class RulesService : IRulesService, IDisposable
{
    private static readonly ILogger _log = Log.ForContext<RulesService>();

    public const string FileName = "rules.yml";

    private readonly string _path;
    private readonly IConfigService _config;
    private readonly BehaviorSubject<LoadedRules> _rules;
    private readonly FileSystemWatcher? _watcher;
    private readonly IDisposable _subscriptions;
    private readonly object _gate = new();

    public IObservable<LoadedRules> Rules => _rules;
    public LoadedRules CurrentRules => _rules.Value;

    public static string DefaultPath() => Path.Combine(ConfigService.ResolveConfigDir(), FileName);

    public RulesService(IConfigService config, string? path = null)
    {
        _config = config;
        _path = path ?? DefaultPath();
        _rules = new BehaviorSubject<LoadedRules>(Load(_path, config.CurrentConfig, LoadedRules.None));

        var triggers = new List<IObservable<object>>();

        // Resolve symlinks so the watcher sees changes to the real file, not just the link entry
        var resolvedPath = TryResolve(_path);
        var dir = Path.GetDirectoryName(resolvedPath);
        var file = Path.GetFileName(resolvedPath);
        if (dir != null && Directory.Exists(dir))
        {
            // Watch the directory so the file appearing, being replaced by rename (atomic save) or deleted is noticed too
            _watcher = new FileSystemWatcher(dir, file)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            triggers.Add(Observable.FromEventPattern<FileSystemEventHandler, FileSystemEventArgs>(
                h => _watcher.Changed += h, h => _watcher.Changed -= h).Select(_ => (object)1));
            triggers.Add(Observable.FromEventPattern<FileSystemEventHandler, FileSystemEventArgs>(
                h => _watcher.Created += h, h => _watcher.Created -= h).Select(_ => (object)1));
            triggers.Add(Observable.FromEventPattern<FileSystemEventHandler, FileSystemEventArgs>(
                h => _watcher.Deleted += h, h => _watcher.Deleted -= h).Select(_ => (object)1));
            triggers.Add(Observable.FromEventPattern<RenamedEventHandler, RenamedEventArgs>(
                h => _watcher.Renamed += h, h => _watcher.Renamed -= h).Select(_ => (object)1));
        }

        // Bank names are validated against config.yml, so a config change can change the verdict
        triggers.Add(config.Config.Skip(1).Select(_ => (object)1));

        _subscriptions = triggers.Merge()
            .Throttle(TimeSpan.FromMilliseconds(300))
            .Subscribe(_ => Reload(), ex => _log.Error(ex, "Watching {Path} failed", _path));
    }

    private void Reload()
    {
        lock (_gate)
        {
            _rules.OnNext(Load(_path, _config.CurrentConfig, _rules.Value));
        }
    }

    private static string TryResolve(string path)
    {
        try
        {
            return File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path;
        }
        catch (IOException)
        {
            return path;
        }
    }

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

    public void Dispose()
    {
        _subscriptions.Dispose();
        _watcher?.Dispose();
        _rules.Dispose();
    }
}
