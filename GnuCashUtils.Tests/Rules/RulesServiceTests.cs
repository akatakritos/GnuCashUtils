using AwesomeAssertions;
using GnuCashUtils.Core;
using GnuCashUtils.Rules;
using NSubstitute;
using static GnuCashUtils.Tests.Rules.RuleTestHelpers;

namespace GnuCashUtils.Tests.Rules;

public class RulesServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"rules-{Guid.NewGuid():N}");
    private string RulesPath => Path.Combine(_dir, "rules.yml");

    private readonly AppConfig _appConfig = new() { Banks = [new BankConfig { Name = "Discover" }] };

    public RulesServiceTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private RulesService Build()
    {
        var config = Substitute.For<IConfigService>();
        config.CurrentConfig.Returns(_appConfig);
        return new RulesService(config, RulesPath);
    }

    [Fact]
    public void AMissingFileMeansNoRules()
    {
        var svc = Build();

        svc.CurrentRules.Rules.Should().BeEmpty();
        svc.CurrentRules.Problems.Should().BeEmpty();
    }

    [Fact]
    public void AValidFileLoadsAndCompiles()
    {
        File.WriteAllText(RulesPath, PortedRules);

        var svc = Build();

        svc.CurrentRules.Rules.Select(r => r.Name).Should().Equal("gas snack", "QuikTrip gas");
        svc.CurrentRules.Problems.Should().BeEmpty();
        svc.CurrentRules.Compiled.Evaluate("QT 55", 30, null).Account.Should().Be("Expenses:Auto:Gas");
    }

    [Fact]
    public void MalformedYamlOnFirstLoadGivesNoRulesAndAProblemWithoutThrowing()
    {
        File.WriteAllText(RulesPath, "rules:\n  - name: [oops\n");

        var svc = Build();

        svc.CurrentRules.Rules.Should().BeEmpty();
        svc.CurrentRules.HasErrors.Should().BeTrue();
        svc.CurrentRules.Problems[0].Message.Should().StartWith("Malformed YAML");
    }

    [Fact]
    public void UnknownKeysAreReported()
    {
        File.WriteAllText(RulesPath, "rules:\n  - name: r\n    colour: red\n    when: { type: description, pattern: x }\n    then: [ { type: set_account, account: A } ]\n");

        var svc = Build();

        svc.CurrentRules.HasErrors.Should().BeTrue();
        svc.CurrentRules.Problems.Should().Contain(p => p.Message.Contains("colour"));
    }

    [Fact]
    public void ValidationErrorsRejectTheFileIncludingUnknownBanks()
    {
        File.WriteAllText(RulesPath, "rules:\n  - name: r\n    when: { type: bank, banks: [Nowhere] }\n    then: [ { type: set_account, account: A } ]\n");

        var svc = Build();

        svc.CurrentRules.Rules.Should().BeEmpty();
        svc.CurrentRules.Problems.Should().Contain(p => p.Message.Contains("unknown bank 'Nowhere'"));
    }

    [Fact]
    public void LoadKeepsTheLastGoodRulesWhenTheNewContentIsBroken()
    {
        File.WriteAllText(RulesPath, PortedRules);
        var good = RulesService.Load(RulesPath, _appConfig, LoadedRules.None);

        File.WriteAllText(RulesPath, "rules: [ this is: not valid");
        var after = RulesService.Load(RulesPath, _appConfig, good);

        after.Rules.Should().BeEquivalentTo(good.Rules);
        after.Compiled.Should().BeSameAs(good.Compiled);
        after.HasErrors.Should().BeTrue();
    }

    [Fact]
    public void ReloadPicksUpEditsAndKeepsLastGoodWhenTheFileBreaks()
    {
        File.WriteAllText(RulesPath, PortedRules);
        var svc = Build();
        svc.CurrentRules.Rules.Should().HaveCount(2);

        File.WriteAllText(RulesPath, RuleYaml.Serialize(ParseRules(PortedRules).Take(1)));
        svc.Reload().Rules.Should().HaveCount(1, "a valid edit is picked up");

        File.WriteAllText(RulesPath, "rules:\n  - name: [broken\n");
        svc.Reload().HasErrors.Should().BeTrue("a broken edit is reported");
        svc.CurrentRules.Rules.Should().HaveCount(1);

        File.WriteAllText(RulesPath, PortedRules);
        svc.Reload().Rules.Should().HaveCount(2, "fixing it recovers");
    }

    [Fact]
    public void ReloadNoticesTheFileBeingCreatedAfterStartup()
    {
        var svc = Build();
        svc.CurrentRules.Rules.Should().BeEmpty();

        File.WriteAllText(RulesPath, PortedRules);

        svc.Reload().Rules.Should().HaveCount(2);
    }
}
