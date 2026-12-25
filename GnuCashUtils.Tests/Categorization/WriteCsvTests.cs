using AwesomeAssertions;
using DynamicData;
using GnuCashUtils.Categorization;
using GnuCashUtils.Core;
using NSubstitute;

namespace GnuCashUtils.Tests.Categorization;

public class WriteCsvTests : IDisposable
{
    private readonly string _outputPath = Path.Combine(Path.GetTempPath(), $"write-csv-{Guid.NewGuid():N}.csv");

    private static readonly Account Checking = new() { Guid = "checking-guid", Name = "Checking", FullName = "Assets:Checking" };
    private static readonly Account Groceries = new() { Guid = "groceries-guid", Name = "Groceries", FullName = "Expenses:Groceries" };

    private static readonly BankConfig Bank = new()
    {
        Name = "Sample",
        Account = "Assets:Checking",
        SignConvention = SignConvention.Debit,
    };

    public void Dispose()
    {
        if (File.Exists(_outputPath))
            File.Delete(_outputPath);
    }

    private async Task<string[]> Write(params CategorizationRowViewModel[] rows)
    {
        var accountStore = Substitute.For<IAccountStore>();
        var accounts = new SourceCache<Account, string>(a => a.Guid);
        accounts.AddOrUpdate([Checking, Groceries]);
        accountStore.Accounts.Returns(accounts);

        var handler = new WriteCsvHandler(accountStore);
        await handler.Handle(new WriteCsv(_outputPath, Bank, rows), CancellationToken.None);

        var text = await File.ReadAllTextAsync(_outputPath);
        text.Should().EndWith("\r\n");
        return text.Split("\r\n")[..^1];
    }

    [Fact]
    public async Task ItWritesAQuotedHeaderAndTwoSplitsPerTransaction()
    {
        var row = new CategorizationRowViewModel(new DateOnly(2024, 3, 5), "Corner \"Market\", Inc", -1234.5m)
        {
            SelectedAccount = Groceries
        };

        var lines = await Write(row);

        lines.Should().HaveCount(3);
        lines[0].Should().Be(
            "\"Date\",\"Transaction ID\",\"Number\",\"Description\",\"Notes\",\"Commodity/Currency\",\"Void Reason\"," +
            "\"Action\",\"Memo\",\"Full Account Name\",\"Account Name\",\"Amount With Sym\",\"Amount Num.\"," +
            "\"Value With Sym\",\"Value Num.\",\"Reconcile\",\"Reconcile Date\",\"Rate/Price\"");

        var bankFields = lines[1].Split("\",\"");
        var transactionId = bankFields[1];
        transactionId.Should().MatchRegex("^[0-9a-f]{32}$");

        lines[1].Should().Be(
            $"\"2024-03-05\",\"{transactionId}\",\"\",\"Corner \"\"Market\"\", Inc\",\"\",\"CURRENCY::USD\",\"\",\"\",\"\"," +
            "\"Assets:Checking\",\"Checking\",\"-$1,234.50\",\"-1234.5\",\"-$1,234.50\",\"-1234.5\",\"c\",\"\",\"1.0000\"");
        lines[2].Should().Be(
            $"\"2024-03-05\",\"{transactionId}\",\"\",\"Corner \"\"Market\"\", Inc\",\"\",\"CURRENCY::USD\",\"\",\"\",\"\"," +
            "\"Expenses:Groceries\",\"Groceries\",\"$1,234.50\",\"1234.5\",\"$1,234.50\",\"1234.5\",\"n\",\"\",\"1.0000\"");
    }

    [Fact]
    public async Task ItWritesTransactionsInCsvOrder()
    {
        var second = new CategorizationRowViewModel(new DateOnly(2024, 3, 6), "Second", 2m, csvIndex: 1) { SelectedAccount = Groceries };
        var first = new CategorizationRowViewModel(new DateOnly(2024, 3, 5), "First", 1m, csvIndex: 0) { SelectedAccount = Groceries };

        var lines = await Write(second, first);

        lines.Should().HaveCount(5);
        lines[1].Should().Contain("\"First\"");
        lines[3].Should().Contain("\"Second\"");
    }

    [Fact]
    public async Task ItLeavesIgnoredRowsOut()
    {
        var kept = new CategorizationRowViewModel(new DateOnly(2024, 3, 5), "Keep", 1m, csvIndex: 0) { SelectedAccount = Groceries };
        var ignored = new CategorizationRowViewModel(new DateOnly(2024, 3, 6), "Skip", 2m, csvIndex: 1) { IsIgnored = true };

        var lines = await Write(kept, ignored);

        lines.Should().HaveCount(3);
        string.Join("\n", lines).Should().NotContain("Skip");
    }

    [Fact]
    public async Task ItWritesRuleMemoAndTagsToBothSplits()
    {
        var row = new CategorizationRowViewModel(new DateOnly(2024, 3, 5), "Gas", -20m) { SelectedAccount = Groceries };
        row.SetFromRules("fill up", [new Tag("car"), new Tag("trip", "ks")], ignored: false);

        var lines = await Write(row);

        foreach (var line in lines.Skip(1))
            line.Should().Contain("\"Gas\",\"#[car] #[trip=ks]\",\"CURRENCY::USD\",\"\",\"\",\"fill up\",");
    }
}
