using AwesomeAssertions;
using GnuCashUtils.Rules;

namespace GnuCashUtils.Tests.Rules;

public class RuleYamlTests
{
    private const string Example = """
        rules:
        - name: gas snack
          description: QT|casey
          max_amount: 10
          account: Expenses:Dining:Quick Service
        - name: QuikTrip gas
          description: QT|casey
          bank: Discover
          account: Expenses:Auto:Gas
          new_description: QuikTrip
        """;

    [Fact]
    public void ItReadsTheDocumentedShape()
    {
        var rules = RuleYaml.Parse(Example);

        rules.Should().HaveCount(2);
        rules[0].Name.Should().Be("gas snack");
        rules[0].MaxAmount.Should().Be(10);
        rules[0].MinAmount.Should().BeNull();
        rules[1].Bank.Should().Be("Discover");
        rules[1].NewDescription.Should().Be("QuikTrip");
    }

    [Fact]
    public void ARoundTripKeepsEverythingAndOmitsUnsetFields()
    {
        var rules = RuleYaml.Parse(Example);

        var text = RuleYaml.Serialize(rules);

        text.Should().NotContain("min_amount").And.NotContain("null");
        RuleYaml.Parse(text).Should().BeEquivalentTo(rules);
    }

    [Fact]
    public void TrickyTextSurvivesARoundTrip()
    {
        string[] tricky = ["a: b", "- dash", "#hash", "'q'", "\"dq\"", "true", "12", "null", "multi\nline", " padded ", "{c}", "[s]", "*star", "back\\slash", "ünï"];
        var rules = tricky.Select((t, i) => new Rule { Name = $"r{i}: {t}", Description = t, Account = "A:" + t, NewDescription = t, Bank = t }).ToList();

        RuleYaml.Parse(RuleYaml.Serialize(rules)).Should().BeEquivalentTo(rules);
    }

    [Fact]
    public void EmptyFilesMeanNoRules()
    {
        RuleYaml.Parse("").Should().BeEmpty();
        RuleYaml.Parse("rules: []").Should().BeEmpty();
    }

    [Theory]
    [InlineData("rules:\n  - name: [unclosed\n")]
    [InlineData("rules:\n- name: r\n  colour: red\n")]
    [InlineData("rules:\n- name: r\n  max_amount: lots\n")]
    [InlineData("rulez: []\n")]
    public void ABrokenFileIsOneReadableError(string yaml)
    {
        var act = () => RuleYaml.Parse(yaml);

        act.Should().Throw<RulesFileException>().Which.Message.Should().StartWith("rules.yml is not valid");
    }
}
