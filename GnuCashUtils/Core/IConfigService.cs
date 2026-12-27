using System;
using System.IO;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace GnuCashUtils.Core;

public interface IConfigService
{
    AppConfig CurrentConfig { get; }
}

/// <summary>
/// config.yml, read once when the app starts. Edits need a restart (rules.yml is the file that changes while the app runs).
/// </summary>
public class ConfigService : IConfigService
{
    public AppConfig CurrentConfig { get; }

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

    /// <exception cref="FileNotFoundException">There is no config.yml at the path.</exception>
    public ConfigService(string? configPath = null)
    {
        CurrentConfig = Load(configPath ?? DefaultConfigPath());
    }

    private static AppConfig Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Config file not found: {path}", path);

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
}
