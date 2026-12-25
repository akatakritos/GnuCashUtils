using System.Reactive.Linq;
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
        config.Config.Returns(Observable.Never<AppConfig>());
        return new RulesService(config, RulesPath);
    }

    private static async Task<bool> Eventually(Func<bool> condition)
    {
        for (var i = 0; i < 100; i++)
        {
            if (condition()) return true;
            await Task.Delay(50);
        }

        return condition();
    }

    [Fact]
    public void AMissingFileMeansNoRules()
    {
        using var svc = Build();

        svc.CurrentRules.Rules.Should().BeEmpty();
        svc.CurrentRules.Problems.Should().BeEmpty();
    }

    [Fact]
    public void AValidFileLoadsAndCompiles()
    {
        File.WriteAllText(RulesPath, PortedRules);

        using var svc = Build();

        svc.CurrentRules.Rules.Select(r => r.Name).Should().Equal("gas snack", "QuikTrip gas");
        svc.CurrentRules.Problems.Should().BeEmpty();
        svc.CurrentRules.Compiled.Evaluate("QT 55", 30, null).Account.Should().Be("Expenses:Auto:Gas");
    }

    [Fact]
    public void ObservableEmitsTheCurrentValueOnSubscribe()
    {
        File.WriteAllText(RulesPath, PortedRules);
        using var svc = Build();

        var first = svc.Rules.Take(1).Wait();

        first.Rules.Should().HaveCount(2);
    }

    [Fact]
    public void MalformedYamlOnFirstLoadGivesNoRulesAndAProblemWithoutThrowing()
    {
        File.WriteAllText(RulesPath, "rules:\n  - name: [oops\n");

        using var svc = Build();

        svc.CurrentRules.Rules.Should().BeEmpty();
        svc.CurrentRules.HasErrors.Should().BeTrue();
        svc.CurrentRules.Problems[0].Message.Should().StartWith("Malformed YAML");
    }

    [Fact]
    public void UnknownKeysAreReported()
    {
        File.WriteAllText(RulesPath, "rules:\n  - name: r\n    colour: red\n    when: { description: x }\n    then: [ { set_account: A } ]\n");

        using var svc = Build();

        svc.CurrentRules.HasErrors.Should().BeTrue();
        svc.CurrentRules.Problems.Should().Contain(p => p.Message.Contains("unknown rule key 'colour'"));
    }

    [Fact]
    public void ValidationErrorsRejectTheFileIncludingUnknownBanks()
    {
        File.WriteAllText(RulesPath, "rules:\n  - name: r\n    when: { bank: Nowhere }\n    then: [ { set_account: A } ]\n");

        using var svc = Build();

        svc.CurrentRules.Rules.Should().BeEmpty();
        svc.CurrentRules.Problems.Should().Contain(p => p.Message.Contains("unknown bank 'Nowhere'"));
    }

    [Fact]
    public void WarningsDoNotRejectTheFile()
    {
        File.WriteAllText(RulesPath, """
            rules:
              - name: a
                when: { description: QT }
                then: [ { set_account: A } ]
              - name: b
                when: { description: QT }
                then: [ { set_account: B } ]
            """);

        using var svc = Build();

        svc.CurrentRules.Rules.Should().HaveCount(2);
        svc.CurrentRules.HasErrors.Should().BeFalse();
        svc.CurrentRules.Problems.Should().ContainSingle();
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
    public async Task ItReloadsWhenTheFileChangesAndKeepsLastGoodWhenItBreaks()
    {
        File.WriteAllText(RulesPath, PortedRules);
        using var svc = Build();
        svc.CurrentRules.Rules.Should().HaveCount(2);

        File.WriteAllText(RulesPath, "rules:\n  - name: only\n    when: { description: x }\n    then: [ { set_account: A } ]\n");
        (await Eventually(() => svc.CurrentRules.Rules.Count == 1)).Should().BeTrue("a valid edit is picked up");

        File.WriteAllText(RulesPath, "rules:\n  - name: [broken\n");
        (await Eventually(() => svc.CurrentRules.HasErrors)).Should().BeTrue("a broken edit is reported");
        svc.CurrentRules.Rules.Select(r => r.Name).Should().Equal("only");

        File.WriteAllText(RulesPath, PortedRules);
        (await Eventually(() => svc.CurrentRules.Rules.Count == 2 && !svc.CurrentRules.HasErrors)).Should().BeTrue("fixing it recovers");
    }

    [Fact]
    public async Task ItNoticesTheFileBeingCreatedAfterStartup()
    {
        using var svc = Build();
        svc.CurrentRules.Rules.Should().BeEmpty();

        File.WriteAllText(RulesPath, PortedRules);

        (await Eventually(() => svc.CurrentRules.Rules.Count == 2)).Should().BeTrue();
    }

    [Fact]
    public async Task ItNoticesAtomicReplaceByRename()
    {
        File.WriteAllText(RulesPath, PortedRules);
        using var svc = Build();

        var temp = RulesPath + ".tmp";
        File.WriteAllText(temp, RuleYaml.Serialize(ParseRules(PortedRules).Take(1)));
        File.Move(temp, RulesPath, overwrite: true);

        (await Eventually(() => svc.CurrentRules.Rules.Count == 1)).Should().BeTrue();
    }

    [Fact]
    public void AConfigStillHoldingTheOldRulesKeyStillLoads()
    {
        var path = Path.Combine(_dir, "config.yml");
        File.WriteAllText(path, "database: /x.gnucash\nrules:\n  - name: old\n    description: QT\n    category: A\nbanks: []\n");

        using var svc = new ConfigService(path);

        svc.CurrentConfig.Database.Should().Be("/x.gnucash");
        svc.CurrentConfig.LegacyRules.Should().NotBeNull();
    }
}
