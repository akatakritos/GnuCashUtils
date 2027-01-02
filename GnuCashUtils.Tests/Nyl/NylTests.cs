using AwesomeAssertions;
using System.Reactive.Linq;
using DynamicData;
using GnuCashUtils.Core;
using GnuCashUtils.Nyl;
using MediatR;
using NSubstitute;
using Unit = System.Reactive.Unit;

namespace GnuCashUtils.Tests.Nyl;

public class NylCsvParserTests
{
    private static async Task<NylParseResult> Parse(string fixture) =>
        await new ParseNylCsvHandler().Handle(new ParseNylCsvRequest(Fixtures.File(fixture)), CancellationToken.None);

    [Fact]
    public async Task ItIgnoresTheLeadingTabsAndHeader()
    {
        var result = await Parse("nyl-sep.csv");

        result.Problems.Should().BeEmpty();
        result.Rows.Should().HaveCount(9);
    }

    [Fact]
    public async Task ItSplitsFundTickerAndAccountNumber()
    {
        var first = (await Parse("nyl-sep.csv")).Rows[0];

        first.Date.Should().Be(new DateOnly(2026, 12, 30));
        first.Ticker.Should().Be("MOEAX");
        first.AccountNumber.Should().Be("1111");
        first.FundName.Should().Be("NYLIM Growth Etf Allocation Fund A");
        first.Shares.Should().Be(15.107m);
        first.Nav.Should().Be(16.08m);
        first.Amount.Should().Be(242.92m);
    }

    [Fact]
    public async Task ItMovesTheTrailingRateOutOfTheTransactionType()
    {
        var rows = (await Parse("nyl-sep.csv")).Rows;

        rows[0].TransactionType.Should().Be("INCOME REINVEST");
        rows[0].Rate.Should().Be(0.24404m);
        rows[3].TransactionType.Should().Be("2026 EMPLOYER CONTR -ACH");
        rows[3].Rate.Should().BeNull();
    }

    [Fact]
    public async Task ItKeepsTheTransactionTypeExactlyAsWrittenIncludingTheRate()
    {
        var rows = (await Parse("nyl-sep.csv")).Rows;

        rows[0].RawType.Should().Be("INCOME REINVEST 0.24404");
        rows[3].RawType.Should().Be("2026 EMPLOYER CONTR -ACH");
    }

    [Fact]
    public async Task ItReadsEveryFundInAMultiFundFile()
    {
        var rows = (await Parse("nyl-ira.csv")).Rows;

        rows.Select(r => r.Ticker).Distinct().Should().BeEquivalentTo("MHCAX", "MLAAX", "MSXAX", "MAPAX", "MCOAX");
        rows.Select(r => r.AccountNumber).Distinct().Should().Equal("2222");
    }

    [Fact]
    public void ItFindsColumnsByHeaderSoReorderedAndExtraColumnsStillRead()
    {
        var result = NylCsvParser.Parse("""
            		Amount, Extra, NAV, Shares, Transaction Type, Fund & Account, Trade Date
            		656.57, x, 16.08, 40.831, INCOME REINVEST 0.24404, Fund A MOEAX | Acct#: ****1111, 12/30/2026
            """);

        result.Problems.Should().BeEmpty();
        var row = result.Rows.Should().ContainSingle().Subject;
        row.Date.Should().Be(new DateOnly(2026, 12, 30));
        row.Ticker.Should().Be("MOEAX");
        row.Shares.Should().Be(40.831m);
        row.Nav.Should().Be(16.08m);
        row.Amount.Should().Be(656.57m);
    }

    [Fact]
    public void ItIgnoresAnythingBeforeTheHeader()
    {
        var result = NylCsvParser.Parse("""
            Some preamble, 01/02/2026, not data
            Trade Date, Fund & Account, Transaction Type, Shares, NAV, Amount
            12/30/2026, Fund A MOEAX | Acct#: ****1111, INCOME REINVEST, 1, 2, 2
            """);

        result.Rows.Should().HaveCount(1);
        result.Problems.Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("12/30/2026, Fund A MOEAX | Acct#: ****1111, INCOME REINVEST, 1, 2, 2")] // no header
    [InlineData("Trade Date, Fund & Account, Transaction Type, Shares, NAV")] // Amount column missing
    public void ItRefusesAFileWithoutAllTheHeaders(string text)
    {
        var act = () => NylCsvParser.Parse(text);

        act.Should().Throw<InvalidDataException>().WithMessage("*header*");
    }

    [Fact]
    public void ItReportsDataLinesItCannotUnderstand()
    {
        var result = NylCsvParser.Parse("""
            Trade Date, Fund & Account, Transaction Type, Shares, NAV, Amount
            12/30/2026, no ticker here, INCOME REINVEST 0.1, 1, 1, 1
            12/30/2026, X MOEAX | Acct#: ****1111, INCOME REINVEST 0.1, abc, 1, 1
            12/30/2026, short
            """);

        result.Rows.Should().BeEmpty();
        result.Problems.Should().HaveCount(3);
    }
}

public class NylResolverTests
{
    private static readonly Account Root = new() { Guid = "root", Name = "Retirement", FullName = "Assets:Retirement" };
    private static readonly Account Sep = new() { Guid = "sep", Name = "SEP", FullName = "Assets:Retirement:SEP", Code = "57001111", Parent = Root };
    private static readonly Account Ira = new() { Guid = "ira", Name = "IRA", FullName = "Assets:Retirement:IRA", Code = "57002222", Parent = Root };
    private static readonly Account Fund = new() { Guid = "moeax", Name = "M-NYLI Growth", FullName = "Assets:Retirement:SEP:M-NYLI Growth", Parent = Sep };
    private static readonly Account Dividends = new() { Guid = "div", Name = "IRA Dividends", FullName = "Income:IRA Dividends" };
    private static readonly Account Gains = new() { Guid = "gains", Name = "IRA Capital Gains", FullName = "Income:IRA Capital Gains" };

    private static readonly Account Cash = new() { Guid = "cash", Name = "NY Life", FullName = "Assets:NY Life" };
    private static readonly Account Contributions = new() { Guid = "contr", Name = "Contributions", FullName = "Income:Contributions" };
    private static readonly Account LongGains = new() { Guid = "lt", Name = "LT Gains", FullName = "Income:LT Gains" };

    private static readonly NylConfig Config = new()
    {
        Parent = "Assets:Retirement",
        Accounts =
        {
            ["SEP"] = new()
            {
                Dividends = "Income:IRA Dividends",
                Purchases = "Income:Contributions",
                LongTermCapGains = "Income:LT Gains",
                ShortTermCapGains = "Income:IRA Capital Gains",
            },
        },
    };

    private static readonly IReadOnlyDictionary<string, string> Tickers = new Dictionary<string, string> { ["moeax"] = "MOEAX" };

    static NylResolverTests() => Sep.Children.Add(Fund);

    private static NylCsvRow Row(string type = "INCOME REINVEST", decimal? rate = 0.24404m, string acct = "1111", string ticker = "MOEAX") =>
        new(2, new DateOnly(2026, 12, 30), "Fund", ticker, acct, type, rate, 40.831m, 16.08m, 656.57m);

    private static readonly Account[] Book = [Root, Sep, Ira, Fund, Dividends, Gains, Cash, Contributions, LongGains];

    private static NylResolution Resolve(NylCsvRow row) => NylResolver.Resolve(row, Config, Book, Tickers);

    [Fact]
    public void ItFindsTheFundByAccountNumberAndTicker()
    {
        var r = Resolve(Row());

        r.Fund.Should().BeSameAs(Fund);
        r.Offset.Should().BeSameAs(Dividends);
        r.Problems.Should().BeEmpty();
    }

    [Theory]
    [InlineData("INCOME REINVEST", "Income:IRA Dividends")]
    [InlineData("STCG REIN", "Income:IRA Capital Gains")]
    [InlineData("CAP GAIN REIN", "Income:LT Gains")]
    [InlineData("2026 EMPLOYER CONTR -ACH", "Income:Contributions")]
    public void ItPicksTheOffsetFromTheKindOfTransactionForTheChosenAccount(string type, string expected) =>
        Resolve(Row(type)).Offset!.FullName.Should().Be(expected);

    [Fact]
    public void ItUsesTheTransactionTypeFromTheFileAsTheDescription()
    {
        var row = Row("INCOME REINVEST", 0.24404m) with { RawType = "INCOME REINVEST 0.24404" };

        Resolve(row).Description.Should().Be("INCOME REINVEST 0.24404");
    }

    [Fact]
    public void ItLeavesUnknownThingsNullWithAProblemInsteadOfGuessing()
    {
        var unknownAccount = Resolve(Row(acct: "9999"));
        unknownAccount.NylAccount.Should().BeNull();
        unknownAccount.Fund.Should().BeNull();
        unknownAccount.Offset.Should().BeNull();
        unknownAccount.Problems.Should().ContainSingle().Which.Should().Contain("9999");

        var unknownTicker = Resolve(Row(ticker: "ZZZZZ"));
        unknownTicker.Fund.Should().BeNull();
        unknownTicker.Problems.Should().ContainSingle().Which.Should().Contain("ZZZZZ");

        var unknownType = Resolve(Row("SOMETHING NEW"));
        unknownType.Offset.Should().BeNull();
        unknownType.Problems.Should().ContainSingle().Which.Should().Contain("SOMETHING NEW");
    }

    [Fact]
    public void ItFindsTheNylAccountFromTheEndOfItsAccountCode()
    {
        Resolve(Row(acct: "1111")).NylAccount.Should().BeSameAs(Sep);
        Resolve(Row(acct: "2222")).NylAccount.Should().BeSameAs(Ira);
    }

    [Fact]
    public void ItDoesNotUseAccountsWithoutACodeOrOutsideTheParent()
    {
        var noCode = new Account { Guid = "n", Name = "NoCode", FullName = "Assets:Retirement:NoCode", Parent = Root };
        var elsewhere = new Account { Guid = "e", Name = "Elsewhere", FullName = "Assets:Other:Elsewhere", Code = "57009999" };

        NylResolver.Resolve(Row(acct: "9999"), Config, [Root, noCode, elsewhere], Tickers)
            .NylAccount.Should().BeNull();
    }

    [Fact]
    public void ItRefusesToGuessWhenTwoAccountsShareTheSameEnding()
    {
        var twin = new Account { Guid = "t", Name = "Twin", FullName = "Assets:Retirement:Twin", Code = "99991111", Parent = Root };

        var r = NylResolver.Resolve(Row(), Config, [Root, Sep, twin], Tickers);

        r.NylAccount.Should().BeNull();
        r.Problems.Should().ContainSingle().Which.Should().Contain("2 accounts");
    }

    [Fact]
    public void ItReportsAnAccountThatIsNotConfigured()
    {
        var r = Resolve(Row(acct: "2222"));

        r.NylAccount.Should().BeSameAs(Ira);
        r.Offset.Should().BeNull();
        r.Problems.Should().Contain(p => p.Contains("IRA") && p.Contains("nyl.accounts"));
    }

    [Fact]
    public void ItReportsAnOffsetThatIsMissingFromTheBook()
    {
        var r = NylResolver.Resolve(Row("CAP GAIN REIN"), Config, [Root, Sep, Fund], Tickers);

        r.Offset.Should().BeNull();
        r.Problems.Should().ContainSingle().Which.Should().Contain("Income:LT Gains");
    }
}

public class NylKindTests
{
    [Theory]
    [InlineData("INCOME REINVEST", NylKind.Dividends)]
    [InlineData("STCG REIN", NylKind.ShortTermCapGains)]
    [InlineData("CAP GAIN REIN", NylKind.LongTermCapGains)]
    [InlineData("2026 EMPLOYER CONTR -ACH", NylKind.Purchases)]
    [InlineData("Automatic Purchase -ACH", NylKind.Purchases)]
    [InlineData("2026 Participant Cont -ACH", NylKind.Purchases)]
    [InlineData("2026 Employee Contribution", NylKind.Purchases)]
    public void ItClassifiesTheTransactionTypesInTheExports(string type, NylKind expected) =>
        NylKinds.Classify(type).Should().Be(expected);

    [Theory]
    [InlineData("SOMETHING NEW")]
    [InlineData("CONTINUING EDUCATION")] // starts with CONT but isn't a contribution
    public void ItDoesNotClassifySomethingItDoesNotKnow(string type) =>
        NylKinds.Classify(type).Should().BeNull();
}

public class FetchFundAccountsHandlerTests : IDisposable
{
    private readonly TestGnuCashDb _db = new();
    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task ItMapsAccountsToTheirTickerAndSkipsCurrencyAccounts()
    {
        _db.WithCommodity("usd", "CURRENCY", "USD")
            .WithCommodity("c1", "MutualFunds", "MOEAX")
            .WithAccount("fund", "c1")
            .WithAccount("cash", "usd");

        var result = await new FetchFundAccountsHandler(_db.ConnectionFactory)
            .Handle(new FetchFundAccounts(), CancellationToken.None);

        result.Should().BeEquivalentTo(new Dictionary<string, string> { ["fund"] = "MOEAX" });
    }
}

public class WriteNylCsvHandlerTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nyl-{Guid.NewGuid():N}.csv");
    public void Dispose() => File.Delete(_path);

    [Fact]
    public async Task ItWritesSharesOnTheFundSplitAndDollarsOnTheOffset()
    {
        var fund = new Account { Name = "M-NYLI Growth", FullName = "Assets:SEP:M-NYLI Growth" };
        var income = new Account { Name = "IRA Dividends", FullName = "Income:IRA Dividends" };

        await new WriteNylCsvHandler().Handle(new WriteNylCsv(_path,
            [new NylTransaction(new DateOnly(2026, 12, 30), "Income Reinvest 0.24404", fund, income, 40.831m, 16.08m, 656.57m)]),
            CancellationToken.None);

        var lines = File.ReadAllLines(_path);
        lines.Should().HaveCount(3);
        var fundSplit = lines[1].Split("\",\"").Select(f => f.Trim('"')).ToArray();
        var offsetSplit = lines[2].Split("\",\"").Select(f => f.Trim('"')).ToArray();

        fundSplit[0].Should().Be("2026-12-30");
        fundSplit[1].Should().Be(offsetSplit[1], "both splits share one transaction id");
        fundSplit[7].Should().Be("Buy");
        fundSplit[9].Should().Be("Assets:SEP:M-NYLI Growth");
        fundSplit[12].Should().Be("40.831");
        fundSplit[14].Should().Be("656.57");
        fundSplit[17].Should().Be("16.0800");

        offsetSplit[9].Should().Be("Income:IRA Dividends");
        offsetSplit[12].Should().Be("-656.57");
        offsetSplit[14].Should().Be("-656.57");
    }
}

public class NylScreenViewModelTests
{
    private static readonly Account Root = new() { Guid = "root", Name = "Retirement", FullName = "Assets:Retirement" };
    private static readonly Account Sep = new() { Guid = "sep", Name = "SEP", FullName = "Assets:Retirement:SEP", Code = "57001111", Parent = Root };
    private static readonly Account Fund = new() { Guid = "moeax", Name = "Fund", FullName = "Assets:Retirement:SEP:Fund", Parent = Sep };
    private static readonly Account Dividends = new() { Guid = "div", Name = "Dividends", FullName = "Income:Dividends" };
    private static readonly Account Other = new() { Guid = "other", Name = "Other", FullName = "Income:Other" };

    private static NylScreenViewModel Build(params NylCsvRow[] rows)
    {
        Sep.Children.Clear();
        Sep.Children.Add(Fund);
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<ParseNylCsvRequest>(), Arg.Any<CancellationToken>())
            .Returns(new NylParseResult(rows, []));
        mediator.Send(Arg.Any<FetchFundAccounts>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { ["moeax"] = "MOEAX" });

        var config = Substitute.For<IConfigService>();
        config.CurrentConfig.Returns(new AppConfig
        {
            Nyl = new NylConfig
            {
                Parent = Root.FullName,
                Accounts = { ["SEP"] = new() { Dividends = Dividends.FullName, Purchases = Other.FullName, LongTermCapGains = Other.FullName, ShortTermCapGains = Other.FullName } }
            }
        });

        var accounts = new SourceCache<Account, string>(a => a.Guid);
        accounts.AddOrUpdate([Root, Sep, Fund, Dividends, Other]);
        var store = Substitute.For<IAccountStore>();
        store.Accounts.Returns(accounts);

        var vm = new NylScreenViewModel(mediator, config, store);
        vm.ShowError.RegisterHandler(ctx => ctx.SetOutput(Unit.Default));
        vm.Activator.Activate();
        return vm;
    }

    private static NylCsvRow Row(string type, string acct = "1111") =>
        new(1, new DateOnly(2026, 12, 30), "Fund", "MOEAX", acct, type, null, 1m, 10m, 10m);

    [Fact]
    public async Task ItAutoResolvesRowsAndLeavesUnknownOnesInvalid()
    {
        var vm = Build(Row("INCOME REINVEST"), Row("MYSTERY"));
        await vm.LoadCsv("x.csv", TestContext.Current.CancellationToken);

        vm.Rows.Should().HaveCount(2);
        vm.Rows[0].IsValid.Should().BeTrue();
        vm.Rows[1].IsValid.Should().BeFalse();
        vm.Rows[1].ProblemText.Should().Contain("MYSTERY");
        vm.InvalidCount.Should().Be(1);
    }

    [Fact]
    public async Task ItRoutesEachRowToTheAccountItsNumberBelongsTo()
    {
        var vm = Build(Row("INCOME REINVEST"), Row("INCOME REINVEST", "9999"));
        await vm.LoadCsv("x.csv", TestContext.Current.CancellationToken);

        vm.Rows[0].NylAccountName.Should().Be("SEP");
        vm.Rows[0].FundAccount.Should().BeSameAs(Fund);
        vm.Rows[1].NylAccountName.Should().BeEmpty();
        vm.Rows[1].IsValid.Should().BeFalse();
        vm.Rows[1].ProblemText.Should().Contain("9999");
    }

    [Fact]
    public async Task ItShowsAnErrorInsteadOfThrowingWhenTheFileHasNoHeader()
    {
        var vm = Build();
        var mediator = Substitute.For<IMediator>();
        var config = Substitute.For<IConfigService>();
        config.CurrentConfig.Returns(new AppConfig());
        var store = Substitute.For<IAccountStore>();
        store.Accounts.Returns(new SourceCache<Account, string>(a => a.Guid));
        mediator.Send(Arg.Any<ParseNylCsvRequest>(), Arg.Any<CancellationToken>())
            .Returns<NylParseResult>(_ => throw new InvalidDataException("no header row"));
        var broken = new NylScreenViewModel(mediator, config, store);
        string? shown = null;
        broken.ShowError.RegisterHandler(ctx => { shown = ctx.Input; ctx.SetOutput(Unit.Default); });

        await broken.LoadCsv("bad.csv", TestContext.Current.CancellationToken);

        shown.Should().Contain("bad.csv").And.Contain("no header row");
        broken.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task ItDropsTheProblemTextFromTheTooltipOnceTheRowIsFixed()
    {
        var vm = Build(Row("MYSTERY"));
        await vm.LoadCsv("x.csv", TestContext.Current.CancellationToken);
        vm.Rows[0].StatusTip.Should().Contain("MYSTERY").And.Contain("Unrecognised");

        vm.Rows[0].OffsetAccount = Other;

        vm.Rows[0].StatusTip.Should().NotContain("Unrecognised");
    }

    [Fact]
    public async Task ItCanSaveWhenEveryRowResolvedOnItsOwn()
    {
        var vm = Build(Row("INCOME REINVEST"));
        await vm.LoadCsv("x.csv", TestContext.Current.CancellationToken);

        vm.InvalidCount.Should().Be(0);
        (await vm.SaveCommand.CanExecute.FirstAsync()).Should().BeTrue();
    }

    [Fact]
    public async Task ItCannotSaveUntilEveryRowIsFixed()
    {
        var vm = Build(Row("MYSTERY"));
        await vm.LoadCsv("x.csv", TestContext.Current.CancellationToken);

        (await vm.SaveCommand.CanExecute.FirstAsync()).Should().BeFalse();

        vm.Rows[0].OffsetAccount = Other;

        (await vm.SaveCommand.CanExecute.FirstAsync()).Should().BeTrue();
        vm.InvalidCount.Should().Be(0);
    }
}
