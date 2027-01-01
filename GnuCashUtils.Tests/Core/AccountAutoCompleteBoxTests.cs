using AwesomeAssertions;
using GnuCashUtils.Core.Controls;

namespace GnuCashUtils.Tests.Core;

public class AccountAutoCompleteBoxTests
{
    [Theory]
    [InlineData("gas", "Expenses:Auto:Gas", "Expenses:Auto:Gas Cards")]
    [InlineData("gas", "Expenses:Auto:Gas Cards", "Expenses:Gas:Other")]
    [InlineData("gas", "Expenses:Gas:Other", "Expenses:Natural Gas")]
    [InlineData("gas", "Expenses:Natural Gas", "Expenses:Vegas:Food")]
    [InlineData("expenses:auto", "Expenses:Auto", "Expenses:Auto:Gas")]
    public void RanksTheBetterMatchLower(string search, string better, string worse) =>
        AccountAutoCompleteBox.Rank(search, better).Should().BeLessThan(AccountAutoCompleteBox.Rank(search, worse));
}
