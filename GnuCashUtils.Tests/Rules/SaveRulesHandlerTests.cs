using AwesomeAssertions;
using GnuCashUtils.Rules;
using static GnuCashUtils.Tests.Rules.RuleTestHelpers;

namespace GnuCashUtils.Tests.Rules;

public class SaveRulesHandlerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"save-rules-{Guid.NewGuid():N}");
    private string RulesPath => Path.Combine(_dir, "rules.yml");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private Task Save(IReadOnlyList<Rule> rules, string? path = null) =>
        new SaveRulesHandler().Handle(new SaveRules(rules, path ?? RulesPath), CancellationToken.None);

    private static readonly Rule Everything = new("everything",
        new AllCondition([
            new DescriptionCondition("QT|casey"),
            new AmountLessThan(1), new AmountAtMost(2), new AmountGreaterThan(3), new AmountAtLeast(4), new AmountEquals(5.25m), new AmountBetween(6, 7),
            new BankCondition(["Discover", "Chase"]),
            new NotCondition(new AnyCondition([new BankCondition(["X"]), new DescriptionCondition("y: z")])),
        ]),
        [new SetAccountAction("A:B"), new SetDescriptionAction("d"), new SetMemoAction("m"), new AddTagAction("t=v"), new IgnoreAction(true)],
        Note: "a note: with colon", Enabled: false, Stop: false);

    [Fact]
    public async Task ItRoundTripsEveryFieldAndAction()
    {
        await Save([Everything]);

        var loaded = RuleYaml.Parse(await File.ReadAllTextAsync(RulesPath, TestContext.Current.CancellationToken));

        loaded.Problems.Should().BeEmpty();
        Dump(loaded.Rules).Should().Be(Dump(Everything));
    }

    [Fact]
    public async Task ItPreservesRuleOrder()
    {
        var rules = Enumerable.Range(1, 12)
            .Select(i => new Rule($"rule {i}", new DescriptionCondition($"d{i}"), [new SetAccountAction($"Expenses:{i}")]))
            .Reverse()
            .ToList();

        await Save(rules);

        RuleYaml.Parse(await File.ReadAllTextAsync(RulesPath, TestContext.Current.CancellationToken)).Rules.Select(r => r.Name)
            .Should().Equal(rules.Select(r => r.Name));
    }

    [Fact]
    public async Task ItReplacesTheFileAtomicallyAndLeavesNoTempFiles()
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(RulesPath, "old content", TestContext.Current.CancellationToken);

        await Save([Everything]);

        (await File.ReadAllTextAsync(RulesPath, TestContext.Current.CancellationToken)).Should().Contain("everything").And.NotContain("old content");
        Directory.GetFiles(_dir).Should().Equal(RulesPath);
    }

    [Fact]
    public async Task ItCreatesTheConfigDirectoryWhenMissing()
    {
        await Save([Everything], Path.Combine(_dir, "nested", "deeper", "rules.yml"));

        File.Exists(Path.Combine(_dir, "nested", "deeper", "rules.yml")).Should().BeTrue();
    }

    [Fact]
    public async Task ItWritesThroughASymlinkInsteadOfReplacingIt()
    {
        Directory.CreateDirectory(_dir);
        var realDir = Path.Combine(_dir, "real");
        Directory.CreateDirectory(realDir);
        var real = Path.Combine(realDir, "rules.yml");
        await File.WriteAllTextAsync(real, "rules: []\n", TestContext.Current.CancellationToken);
        File.CreateSymbolicLink(RulesPath, real);

        await Save([Everything]);

        new FileInfo(RulesPath).LinkTarget.Should().Be(real, "the symlink must survive");
        (await File.ReadAllTextAsync(real, TestContext.Current.CancellationToken)).Should().Contain("everything");
    }

    [Fact]
    public async Task ItWritesAnEmptyRuleListThatParsesBack()
    {
        await Save([]);

        var parsed = RuleYaml.Parse(await File.ReadAllTextAsync(RulesPath, TestContext.Current.CancellationToken));
        parsed.Problems.Should().BeEmpty();
        parsed.Rules.Should().BeEmpty();
    }

    [Fact]
    public async Task ItDoesNotTouchConfigYml()
    {
        Directory.CreateDirectory(_dir);
        var config = Path.Combine(_dir, "config.yml");
        await File.WriteAllTextAsync(config, "database: x\n# comment\n", TestContext.Current.CancellationToken);

        await Save([Everything]);

        (await File.ReadAllTextAsync(config, TestContext.Current.CancellationToken)).Should().Be("database: x\n# comment\n");
    }
}
