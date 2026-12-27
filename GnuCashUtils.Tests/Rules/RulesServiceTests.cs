using AwesomeAssertions;
using GnuCashUtils.Core;
using GnuCashUtils.Rules;
using NSubstitute;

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

    private const string Good = "rules:\n- name: a\n  description: QT\n  account: Expenses:A\n";

    [Fact]
    public void AMissingFileMeansNoRules()
    {
        var svc = Build();

        svc.CurrentRules.Rules.Should().BeEmpty();
        svc.CurrentRules.HasProblems.Should().BeFalse();
    }

    [Fact]
    public void AValidFileLoads()
    {
        File.WriteAllText(RulesPath, Good);

        var svc = Build();

        svc.CurrentRules.Match("THE QT STORE", 5, null)!.Name.Should().Be("a");
    }

    [Fact]
    public void ValidationProblemsRejectTheFileAndNameTheRule()
    {
        File.WriteAllText(RulesPath, "rules:\n- name: r\n  bank: Nowhere\n  account: A\n- name: R\n  description: x\n  account: A\n");

        var svc = Build();

        svc.CurrentRules.Rules.Should().BeEmpty();
        svc.CurrentRules.Problems.Should().Contain(p => p.Contains("rule 'r': unknown bank 'Nowhere'"))
            .And.Contain(p => p.Contains("name is used by 2 rules"));
    }

    [Fact]
    public void ReloadPicksUpEditsAndKeepsTheLastGoodRulesWhenTheFileBreaks()
    {
        File.WriteAllText(RulesPath, Good);
        var svc = Build();

        File.WriteAllText(RulesPath, Good + "- name: b\n  description: SHELL\n  account: Expenses:B\n");
        svc.Reload().Rules.Should().HaveCount(2, "an edit is picked up");

        File.WriteAllText(RulesPath, "rules:\n  - name: [broken\n");
        var broken = svc.Reload();
        broken.HasProblems.Should().BeTrue();
        broken.Rules.Should().HaveCount(2, "the last good rules stay in use");

        File.WriteAllText(RulesPath, Good);
        svc.Reload().Should().Match<LoadedRules>(r => r.Rules.Count == 1 && !r.HasProblems);
    }

    [Fact]
    public void ReloadNoticesTheFileBeingCreatedAfterStartup()
    {
        var svc = Build();

        File.WriteAllText(RulesPath, Good);

        svc.Reload().Rules.Should().HaveCount(1);
    }
}
