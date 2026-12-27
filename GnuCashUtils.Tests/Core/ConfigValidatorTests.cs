using AwesomeAssertions;
using GnuCashUtils.Core;

namespace GnuCashUtils.Tests.Core;

public class ConfigValidatorTests : IDisposable
{
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"config-validator-{Guid.NewGuid():N}.gnucash");

    public ConfigValidatorTests() => File.WriteAllText(_db, "");

    public void Dispose() => File.Delete(_db);

    private AppConfig Valid() => new()
    {
        Database = _db,
        Banks =
        [
            new BankConfig
            {
                Name = "Discover",
                Match = @"Discover-\d+\.csv$",
                Skip = 1,
                Headers = "{date:MM/dd/yyyy},_,{description},{amount},_",
                Account = "Liabilities:Discover",
            }
        ],
    };

    [Fact]
    public void AValidConfigHasNoProblems()
    {
        ConfigValidator.Validate(Valid()).Should().BeEmpty();
    }

    [Fact]
    public void AConfigWithNoBanksIsValid()
    {
        var config = Valid();
        config.Banks.Clear();

        ConfigValidator.Validate(config).Should().BeEmpty();
    }

    [Fact]
    public void AMissingDatabaseFileIsReported()
    {
        var config = Valid();
        config.Database = "/does/not/exist.gnucash";

        ConfigValidator.Validate(config).Should().ContainSingle().Which.Should().Contain("Database file not found: /does/not/exist.gnucash");
    }

    [Fact]
    public void AnEmptyDatabaseIsReported()
    {
        var config = Valid();
        config.Database = "";

        ConfigValidator.Validate(config).Should().ContainSingle().Which.Should().Contain("No database configured");
    }

    [Fact]
    public void ABankWithoutANameIsReportedByPosition()
    {
        var config = Valid();
        config.Banks[0].Name = "";

        ConfigValidator.Validate(config).Should().ContainSingle().Which.Should().Be("bank #1 has no name.");
    }

    [Fact]
    public void DuplicateBankNamesAreReportedIgnoringCase()
    {
        var config = Valid();
        config.Banks.Add(new BankConfig
        {
            Name = "DISCOVER", Match = "x", Headers = "{date},{description},{amount}", Account = "Assets:Other",
        });

        ConfigValidator.Validate(config).Should().ContainSingle().Which.Should().Contain("defined more than once");
    }

    [Fact]
    public void AnInvalidMatchRegexIsReported()
    {
        var config = Valid();
        config.Banks[0].Match = "([unclosed";

        ConfigValidator.Validate(config).Should().ContainSingle().Which.Should().Contain("bank 'Discover': match is not a valid regular expression");
    }

    [Fact]
    public void AMissingMatchIsReported()
    {
        var config = Valid();
        config.Banks[0].Match = "";

        ConfigValidator.Validate(config).Should().ContainSingle().Which.Should().Be("bank 'Discover': match is required.");
    }

    [Fact]
    public void HeadersMustMapDateDescriptionAndAmount()
    {
        var config = Valid();
        config.Banks[0].Headers = "{date},_,_";

        ConfigValidator.Validate(config).Should().ContainSingle()
            .Which.Should().Be("bank 'Discover': headers must include {description}, {amount}.");
    }

    [Fact]
    public void ANegativeSkipAndMissingAccountAreReported()
    {
        var config = Valid();
        config.Banks[0].Skip = -1;
        config.Banks[0].Account = " ";

        ConfigValidator.Validate(config).Should().BeEquivalentTo(
            "bank 'Discover': skip cannot be negative.",
            "bank 'Discover': account is required.");
    }

    [Fact]
    public void EveryProblemIsReportedTogether()
    {
        var config = Valid();
        config.Database = "";
        config.Banks[0].Match = "";
        config.Banks[0].Headers = "";

        ConfigValidator.Validate(config).Should().HaveCount(3);
    }

    [Fact]
    public void EnsureValidThrowsWithAllProblemsInTheMessage()
    {
        var config = Valid();
        config.Database = "";
        config.Banks[0].Account = "";

        var act = () => ConfigValidator.EnsureValid(config);

        act.Should().Throw<InvalidConfigException>()
            .Which.Message.Should().Contain("config.yml is not valid")
            .And.Contain("No database configured")
            .And.Contain("account is required");
    }

    [Fact]
    public void EnsureValidDoesNothingForAValidConfig()
    {
        var act = () => ConfigValidator.EnsureValid(Valid());

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(ConfigValidator.PlaceholderTiingoKey)]
    public void AMissingOrPlaceholderTiingoKeyIsAProblem(string key)
    {
        var config = Valid();
        config.Api.Tiingo.ApiKey = key;

        ConfigValidator.TiingoKeyProblem(config).Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void ARealLookingTiingoKeyIsNotAProblem()
    {
        var config = Valid();
        config.Api.Tiingo.ApiKey = "0123456789abcdef";

        ConfigValidator.TiingoKeyProblem(config).Should().BeNull();
    }

    [Fact]
    public void ABadTiingoKeyDoesNotStopTheAppFromStarting()
    {
        var config = Valid();
        config.Api.Tiingo.ApiKey = "";

        ConfigValidator.Validate(config).Should().BeEmpty();
    }
}
