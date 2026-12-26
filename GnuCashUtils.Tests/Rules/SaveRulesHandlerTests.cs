using AwesomeAssertions;
using GnuCashUtils.Rules;

namespace GnuCashUtils.Tests.Rules;

public class SaveRulesHandlerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"save-rules-{Guid.NewGuid():N}");
    private string RulesPath => Path.Combine(_dir, "rules.yml");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static Rule R(string name) => new() { Name = name, Description = "QT: " + name, Account = "Expenses:X" };

    [Fact]
    public async Task ItCreatesTheFileAndItsDirectoryAndReadsBack()
    {
        await new SaveRulesHandler().Handle(new SaveRules([R("a"), R("b")], RulesPath), CancellationToken.None);

        RuleYaml.Parse(File.ReadAllText(RulesPath)).Select(r => r.Name).Should().Equal("a", "b");
        Directory.GetFiles(_dir).Should().ContainSingle("no temp file is left behind");
    }

    [Fact]
    public async Task ItOverwritesAnExistingFile()
    {
        await new SaveRulesHandler().Handle(new SaveRules([R("a")], RulesPath), CancellationToken.None);
        await new SaveRulesHandler().Handle(new SaveRules([R("b")], RulesPath), CancellationToken.None);

        RuleYaml.Parse(File.ReadAllText(RulesPath)).Select(r => r.Name).Should().Equal("b");
    }

    [Fact]
    public async Task ItWritesThroughASymlinkInsteadOfReplacingIt()
    {
        Directory.CreateDirectory(_dir);
        var real = Path.Combine(_dir, "real.yml");
        File.WriteAllText(real, "rules: []");
        File.CreateSymbolicLink(RulesPath, real);

        await new SaveRulesHandler().Handle(new SaveRules([R("a")], RulesPath), CancellationToken.None);

        new FileInfo(RulesPath).LinkTarget.Should().NotBeNull("it is still a link");
        RuleYaml.Parse(File.ReadAllText(real)).Should().ContainSingle();
    }
}
