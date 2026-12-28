using System.Reflection;

namespace GnuCashUtils.Core;

/// <summary>Build version stamped by MSBuild: the SDK appends the git sha, which the csproj shortens to 7 chars ("0.1.0+abc1234").</summary>
public static class AppVersion
{
    private static readonly string Informational =
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "0.0.0";

    /// <summary>Full string as stamped, e.g. "0.1.0+abc1234".</summary>
    public static string Full => Informational;

    /// <summary>Semantic part only, e.g. "0.1.0".</summary>
    public static string Version => Informational.Split('+')[0];

    /// <summary>Short (7 char) git sha, or null if unknown.</summary>
    public static string? Revision
    {
        get
        {
            var i = Informational.IndexOf('+');
            return i >= 0 ? Informational[(i + 1)..] : null;
        }
    }

    /// <summary>Display form, e.g. "v0.1.0 (abc1234)".</summary>
    public static string Display => Revision is null ? $"v{Version}" : $"v{Version} ({Revision})";
}
