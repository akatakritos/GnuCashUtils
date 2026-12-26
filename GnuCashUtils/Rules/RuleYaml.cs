using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace GnuCashUtils.Rules;

/// <summary>The shape of rules.yml: a list of rules.</summary>
public sealed class RulesFile
{
    public List<Rule> Rules { get; set; } = [];
}

/// <summary>Reads and writes rules.yml. The file is written by the rules editor, not by hand.</summary>
public static class RuleYaml
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .Build();

    private static readonly ISerializer Serializer = new SerializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
        .Build();

    /// <summary>Parses the file. Throws <see cref="RulesFileException"/> with a readable message when it can't.</summary>
    public static List<Rule> Parse(string yaml)
    {
        try
        {
            return Deserializer.Deserialize<RulesFile?>(new StringReader(yaml))?.Rules ?? [];
        }
        catch (YamlException ex)
        {
            throw new RulesFileException($"rules.yml is not valid: {ex.InnerException?.Message ?? ex.Message}");
        }
    }

    public static string Serialize(IEnumerable<Rule> rules) =>
        Serializer.Serialize(new RulesFile { Rules = rules.ToList() });
}

public sealed class RulesFileException(string message) : Exception(message);
