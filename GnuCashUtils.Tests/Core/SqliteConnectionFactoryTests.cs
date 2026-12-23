using AwesomeAssertions;
using GnuCashUtils.Core;

namespace GnuCashUtils.Tests.Core;

public class SqliteConnectionFactoryTests : IDisposable
{
    private readonly TestGnuCashDb _first = new();
    private readonly TestGnuCashDb _second = new();

    public void Dispose()
    {
        _first.Dispose();
        _second.Dispose();
    }

    [Fact]
    public void DatabaseChangedEmitsOnlyWhenSwitchingToADifferentFile()
    {
        var factory = new SqliteConnectionFactory();
        var changes = new List<string>();
        factory.DatabaseChanged.Subscribe(changes.Add);

        factory.SetDatabase(_first.Path);  // initial open isn't a change
        factory.SetDatabase(_first.Path);  // same file again
        factory.SetDatabase(_second.Path);

        changes.Should().Equal(_second.Path);
    }
}
