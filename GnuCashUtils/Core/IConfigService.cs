using System;
using System.IO;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace GnuCashUtils.Core;

public interface IConfigService
{
    IObservable<AppConfig> Config { get; }
    AppConfig CurrentConfig { get; }
}

public class ConfigService : IConfigService, IDisposable
{
    private readonly string _configPath;
    private readonly BehaviorSubject<AppConfig> _config;
    private readonly FileSystemWatcher? _watcher;

    public IObservable<AppConfig> Config => _config;
    public AppConfig CurrentConfig => _config.Value;

    /// <summary>Overrides where config.yml, rules.yml, templates and logs live (used for local development).</summary>
    public const string ConfigDirEnvVar = "GNUCASHUTILS_CONFIG_DIR";

    /// <summary>
    /// The directory holding config.yml, rules.yml, templates/ and logs/. <see cref="ConfigDirEnvVar"/> wins when set;
    /// a relative value is resolved against the repo root (the folder with GnuCashUtils.sln above the running app),
    /// so it behaves the same from `dotnet run` and an IDE. Otherwise it is ~/.config/GnuCashUtils.
    /// </summary>
    public static string ResolveConfigDir()
    {
        var overrideDir = Environment.GetEnvironmentVariable(ConfigDirEnvVar);
        if (overrideDir is { Length: > 0 })
            return Path.IsPathRooted(overrideDir)
                ? overrideDir
                : Path.GetFullPath(overrideDir, FindRepoRoot() ?? Directory.GetCurrentDirectory());

        var xdgConfigHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var baseDir = xdgConfigHome is { Length: > 0 }
            ? xdgConfigHome
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(baseDir, "GnuCashUtils");
    }

    private static string? FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "GnuCashUtils.sln")))
                return dir.FullName;
        return null;
    }

    private static string DefaultConfigPath() => Path.Combine(ResolveConfigDir(), "config.yml");

    public ConfigService(string? configPath = null)
    {
        _configPath = configPath ?? DefaultConfigPath();
        _config = new BehaviorSubject<AppConfig>(Load(_configPath));

        // Resolve symlinks so the watcher sees changes to the real file, not just the link entry
        var resolvedPath = File.ResolveLinkTarget(_configPath, returnFinalTarget: true)?.FullName ?? _configPath;
        var dir = Path.GetDirectoryName(resolvedPath);
        var file = Path.GetFileName(resolvedPath);
        if (dir != null && Directory.Exists(dir))
        {
            _watcher = new FileSystemWatcher(dir, file)
            {
                NotifyFilter = NotifyFilters.LastWrite,
                EnableRaisingEvents = true
            };

            Observable.FromEventPattern<FileSystemEventHandler, FileSystemEventArgs>(
                    h => _watcher.Changed += h,
                    h => _watcher.Changed -= h)
                .Throttle(TimeSpan.FromMilliseconds(300))
                .Subscribe(_ => _config.OnNext(Load(_configPath)));
        }
    }

    private static AppConfig Load(string path)
    {
        if (!File.Exists(path))
            return new AppConfig();

        var yaml = File.ReadAllText(path);
        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .Build();
        var config = deserializer.Deserialize<AppConfig>(yaml);

        // A relative database path is relative to the config file, so a config dir can be moved as a unit
        if (config is { Database: { Length: > 0 } db } && !Path.IsPathRooted(db))
            config.Database = Path.GetFullPath(db, Path.GetDirectoryName(Path.GetFullPath(path))!);
        return config;
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _config.Dispose();
    }
}
