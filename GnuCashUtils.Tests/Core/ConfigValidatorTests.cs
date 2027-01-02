using AwesomeAssertions;
using GnuCashUtils.Core;

namespace GnuCashUtils.Tests.Core;

public class ConfigValidatorTests : IDisposable
{
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"config-validator-{Guid.NewGuid():N}.gnucash");

    private readonly List<string> _extraFiles = [];

    public ConfigValidatorTests() => File.WriteAllBytes(_db, SqliteHeader());

    public void Dispose()
    {
        File.Delete(_db);
        foreach (var f in _extraFiles) File.Delete(f);
    }

    private static byte[] SqliteHeader() => [.. "SQLite format 3\0"u8, .. new byte[84]];

    private string DbWithContent(byte[] content)
    {
        var path = Path.Combine(Path.GetTempPath(), $"config-validator-{Guid.NewGuid():N}.gnucash");
        File.WriteAllBytes(path, content);
        _extraFiles.Add(path);
        return path;
    }

    [Fact]
    public void ACompressedXmlDatabaseIsReportedAsXml()
    {
        var config = Valid();
        config.Database = DbWithContent([0x1F, 0x8B, 0x08, 0x00, 0x00, 0x00]);

        ConfigValidator.Validate(config).Should().ContainSingle()
            .Which.Should().Contain("GnuCash XML file, not a SQLite file").And.Contain("sqlite3");
    }

    [Theory]
    [InlineData("<?xml version=\"1.0\" encoding=\"utf-8\" ?>\n<gnc-v2>")]
    [InlineData("\uFEFF<?xml version=\"1.0\"?>")]
    public void APlainXmlDatabaseIsReportedAsXml(string text)
    {
        var config = Valid();
        config.Database = DbWithContent(new System.Text.UTF8Encoding(false).GetBytes(text));

        ConfigValidator.Validate(config).Should().ContainSingle().Which.Should().Contain("GnuCash XML file");
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello, definitely not a database")]
    public void ANonSqliteNonXmlDatabaseIsReportedGenerically(string text)
    {
        var config = Valid();
        config.Database = DbWithContent(System.Text.Encoding.UTF8.GetBytes(text));

        ConfigValidator.Validate(config).Should().ContainSingle()
            .Which.Should().Contain("is not a SQLite file").And.NotContain("XML");
    }

    [Theory]
    [InlineData("{date:MM/dd/yyyy'},_,{description},{amount}")]
    [InlineData("{date:},_,{description},{amount}")]
    [InlineData("{date:hh:mm},_,{description},{amount}")]
    public void AnInvalidDateFormatIsReported(string headers)
    {
        var config = Valid();
        config.Banks[0].Headers = headers;

        ConfigValidator.Validate(config).Should().ContainSingle()
            .Which.Should().StartWith("bank 'Discover': date format").And.Contain("not a valid date format");
    }

    [Theory]
    [InlineData("{date},_,{description},{amount}")]
    [InlineData("{date:yyyy-MM-dd},{description},{amount}")]
    [InlineData("{date:M/d/yy},{description},{amount}")]
    public void ValidDateFormatsAreAccepted(string headers)
    {
        var config = Valid();
        config.Banks[0].Headers = headers;

        ConfigValidator.Validate(config).Should().BeEmpty();
    }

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
    public void ANylAccountMustNameAllFourOffsets()
    {
        var config = Valid();
        config.Nyl.Accounts["Matt IRA"] = new NylAccountConfig { Dividends = "Income:Dividends", Purchases = "Assets:Cash" };

        var problems = ConfigValidator.Validate(config);

        problems.Should().HaveCount(2);
        problems.Should().Contain(p => p.Contains("Matt IRA") && p.Contains("long_term_cap_gains"));
        problems.Should().Contain(p => p.Contains("Matt IRA") && p.Contains("short_term_cap_gains"));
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
