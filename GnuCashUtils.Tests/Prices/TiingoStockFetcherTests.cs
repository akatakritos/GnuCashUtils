using System.Net;
using System.Net.Http;
using AwesomeAssertions;
using GnuCashUtils.Core;
using GnuCashUtils.Prices;
using NSubstitute;

namespace GnuCashUtils.Tests.Prices;

public class TiingoStockFetcherTests
{
    class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static TiingoStockFetcher Build(StubHandler handler, string apiKey = "secret")
    {
        var config = Substitute.For<IConfigService>();
        config.CurrentConfig.Returns(new AppConfig { Api = new ApiConfig { Tiingo = new TiingoConfig { ApiKey = apiKey } } });
        return new TiingoStockFetcher(
            new HttpClient(handler) { BaseAddress = TiingoStockFetcher.BaseAddress }, config);
    }

    [Fact]
    public async Task ParsesLatestCloseAndDate()
    {
        var handler = new StubHandler(_ => Json(
            """[{"date":"2024-01-05T00:00:00.000Z","close":123.45,"adjClose":120.0}]"""));

        var quotes = await Build(handler).GetLatestQuotes(["VFIAX"], CancellationToken.None);

        quotes.Should().BeEquivalentTo([new StockQuote("VFIAX", new DateOnly(2024, 1, 5), 123.45m)]);
    }

    [Fact]
    public async Task SendsTokenHeaderAndSymbolInPath()
    {
        var handler = new StubHandler(_ => Json("[]"));

        await Build(handler).GetLatestQuotes(["VFIAX"], CancellationToken.None);

        var request = handler.Requests.Single();
        request.RequestUri!.AbsolutePath.Should().Be("/tiingo/daily/VFIAX/prices");
        request.Headers.Authorization!.ToString().Should().Be("Token secret");
    }

    [Fact]
    public async Task OmitsUnknownSymbols()
    {
        var handler = new StubHandler(r => r.RequestUri!.AbsolutePath.Contains("NOPE")
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : Json("""[{"date":"2024-01-05T00:00:00.000Z","close":10}]"""));

        var quotes = await Build(handler).GetLatestQuotes(["NOPE", "VTI"], CancellationToken.None);

        quotes.Select(q => q.Symbol).Should().Equal("VTI");
    }

    [Fact]
    public async Task EmptyResponseOmitsSymbol()
    {
        var handler = new StubHandler(_ => Json("[]"));

        var quotes = await Build(handler).GetLatestQuotes(["VTI"], CancellationToken.None);

        quotes.Should().BeEmpty();
    }

    [Fact]
    public async Task ThrowsHelpfulErrorWhenKeyRejected()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));

        var act = () => Build(handler).GetLatestQuotes(["VTI"], CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*api.tiingo.api_key*");
    }

    [Fact]
    public async Task ThrowsWhenNoKeyConfiguredWithoutCallingApi()
    {
        var handler = new StubHandler(_ => Json("[]"));

        var act = () => Build(handler, apiKey: "").GetLatestQuotes(["VTI"], CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*api.tiingo.api_key*");
        handler.Requests.Should().BeEmpty();
    }
}
