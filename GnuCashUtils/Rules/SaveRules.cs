using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Serilog;

namespace GnuCashUtils.Rules;

/// <summary>
/// Writes the rules to rules.yml (or <paramref name="Path"/>). Only ever touches that one file, never config.yml.
/// </summary>
public record SaveRules(IReadOnlyList<Rule> Rules, string? Path = null) : IRequest;

public class SaveRulesHandler : IRequestHandler<SaveRules>
{
    private static readonly ILogger _log = Log.ForContext<SaveRulesHandler>();

    public async Task Handle(SaveRules request, CancellationToken cancellationToken)
    {
        var path = request.Path ?? RulesService.DefaultPath();

        // Replacing a symlink with a file would silently detach rules.yml from wherever the user keeps it
        var target = ResolveLink(path);
        var dir = System.IO.Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var yaml = RuleYaml.Serialize(request.Rules);

        // Write beside the target and rename over it, so a crash or a watcher never sees a half-written file
        var temp = target + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temp, yaml, new UTF8Encoding(false), cancellationToken);
            File.Move(temp, target, overwrite: true);
        }
        catch
        {
            if (File.Exists(temp)) File.Delete(temp);
            throw;
        }

        _log.Information("Saved {Count} rule(s) to {Path}", request.Rules.Count, target);
    }

    private static string ResolveLink(string path)
    {
        try
        {
            return File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path;
        }
        catch (IOException)
        {
            // Not there yet (first run: even the config directory may not exist)
            return path;
        }
    }
}
