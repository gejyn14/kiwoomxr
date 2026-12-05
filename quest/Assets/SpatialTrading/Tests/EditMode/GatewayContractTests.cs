using System;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SpatialTrading.Domain;
using SpatialTrading.Market;

namespace SpatialTrading.Tests
{
    public sealed class GatewayContractTests
    {
        private static readonly Guid Correlation = Guid.Parse("4604f3f4-8e0e-4e8b-9e93-a69c920df0ac");
        private static JObject Envelope(JToken value = null) => new JObject
        {
            ["instrument_code"] = "005930", ["state"] = value == null ? "UNAVAILABLE" : "DELAYED",
            ["origin"] = "KIWOOM", ["value"] = value,
            ["received_at"] = value == null ? null : "2026-09-17T15:00:00+00:00", ["source_at"] = null,
            ["reason"] = value == null ? "MARKET_CLOSED" : null,
            ["correlation_id"] = Correlation.ToString()
        };
        private static JObject QuoteValue() => JObject.Parse("{\"last_price\":\"123456789.12345678\",\"change\":\"-12.5\",\"change_percent\":null,\"volume\":\"123456789012345678\"}");

        [Test]
        public void ExplicitNullFromGatewayRemainsUnavailableForAllCapabilities()
        {
            var json = Envelope().ToString();
            var quote = GatewayContract.Quote(json, "005930", Correlation);
            Assert.That(quote.State, Is.EqualTo(DataState.Unavailable));
            Assert.That(quote.Value, Is.Null);
            Assert.That(quote.Reason, Is.EqualTo("MARKET_CLOSED"));
            Assert.That(GatewayContract.Candles(json, "005930", Correlation).Value, Is.Null);
            Assert.That(GatewayContract.Book(json, "005930", Correlation).Value, Is.Null);
        }

        [Test]
        public void QuotePreservesDecimalPrecisionNegativeChangeAndLargeQuantity()
        {
            var quote = GatewayContract.Quote(Envelope(QuoteValue()).ToString(), "005930", Correlation).Value;
            Assert.That(quote.LastPrice, Is.EqualTo(123456789.12345678m));
            Assert.That(quote.Change, Is.EqualTo(-12.5m));
            Assert.That(quote.ChangePercent, Is.Null);
            Assert.That(quote.Volume, Is.EqualTo(123456789012345678L));
        }

        [TestCase("origin", "SYNTHETIC")]
        [TestCase("origin", "1")]
        [TestCase("state", "5")]
        [TestCase("state", "999")]
        [TestCase("state", "unavailable")]
        [TestCase("instrument_code", "000660")]
        [TestCase("correlation_id", "00000000-0000-0000-0000-000000000000")]
        [TestCase("received_at", "2026-09-17T15:00:00")]
        [TestCase("received_at", "")]
        public void AmbiguousOrMismatchedEnvelopesAreRejected(string field, string value)
        {
            var root = Envelope(); root[field] = value;
            Assert.Throws<FormatException>(() => GatewayContract.Quote(root.ToString(), "005930", Correlation));
        }

        [TestCase("last_price", "123.45", true)]
        [TestCase("volume", "123", true)]
        [TestCase("last_price", "1e3", false)]
        [TestCase("last_price", "", false)]
        [TestCase("last_price", "1,000", false)]
        [TestCase("volume", "-1", false)]
        [TestCase("volume", "9223372036854775808", false)]
        public void FinancialValuesCannotBeCoercedFromOtherWireTypes(string field, string value, bool number)
        {
            var quote = QuoteValue(); quote[field] = number ? JToken.Parse(value) : new JValue(value);
            Assert.Throws<FormatException>(() => GatewayContract.Quote(Envelope(quote).ToString(), "005930", Correlation));
        }

        [Test]
        public void MissingNullDuplicateAndExtraFieldsAreNotEquivalent()
        {
            var root = Envelope(); root.Remove("value");
            Assert.Throws<FormatException>(() => GatewayContract.Quote(root.ToString(), "005930", Correlation));
            root = Envelope(); root["execute"] = true;
            Assert.Throws<FormatException>(() => GatewayContract.Quote(root.ToString(), "005930", Correlation));
            var duplicate = Envelope().ToString().Replace("\"state\": \"UNAVAILABLE\"", "\"state\": \"LIVE\", \"state\": \"UNAVAILABLE\"");
            Assert.Throws<FormatException>(() => GatewayContract.Quote(duplicate, "005930", Correlation));
            Assert.Throws<FormatException>(() => GatewayContract.Quote(Envelope() + " {}", "005930", Correlation));
        }

        [Test]
        public void CandleCompletenessAndAdjustmentArePreserved()
        {
            var value = JObject.Parse("{\"interval\":\"1D\",\"adjustment\":\"UNADJUSTED\",\"complete_history\":false,\"candles\":[{\"period_key\":\"20260917\",\"open\":\"100\",\"high\":\"110\",\"low\":\"90\",\"close\":\"105\",\"volume\":null,\"complete\":false}]}");
            var series = GatewayContract.Candles(Envelope(value).ToString(), "005930", Correlation).Value;
            Assert.That(series.Adjustment, Is.EqualTo("UNADJUSTED"));
            Assert.That(series.CompleteHistory, Is.False);
            Assert.That(series.Candles[0].Complete, Is.False);
            Assert.That(series.Candles[0].Volume, Is.Null);
        }

        [Test]
        public void BookMissingPriceAndZeroQuantityRemainDifferent()
        {
            var value = JObject.Parse("{\"asks\":[{\"rank\":1,\"price\":null,\"quantity\":\"0\"}],\"bids\":[]}");
            var book = GatewayContract.Book(Envelope(value).ToString(), "005930", Correlation).Value;
            Assert.That(book.Asks[0].Price, Is.Null);
            Assert.That(book.Asks[0].Quantity, Is.Zero);
        }

        static string CandleWith(string extra) => "{\"interval\":\"1D\",\"adjustment\":\"ADJUSTED\",\"complete_history\":false,\"candles\":[{\"period_key\":\"20260917\",\"open\":\"100\",\"high\":\"110\",\"low\":\"90\",\"close\":\"105\",\"volume\":\"10\",\"complete\":true" + extra + "}]}";

        [Test]
        public void CandleReferenceDecodes()
        {
            var value = JObject.Parse(CandleWith(",\"reference\":\"218000\""));
            Assert.That(GatewayContract.Candles(Envelope(value).ToString(), "005930", Correlation).Value.Candles[0].Reference, Is.EqualTo(218000m));
        }

        [TestCase(",\"reference\":null")]
        [TestCase("")]
        public void CandleReferenceNullOrMissingIsNull(string extra)
        {
            var value = JObject.Parse(CandleWith(extra));
            Assert.That(GatewayContract.Candles(Envelope(value).ToString(), "005930", Correlation).Value.Candles[0].Reference, Is.Null);
        }

        [Test]
        public void CandleReferenceZeroIsRejected()
        {
            var value = JObject.Parse(CandleWith(",\"reference\":\"0\""));
            Assert.Throws<ArgumentException>(() => GatewayContract.Candles(Envelope(value).ToString(), "005930", Correlation)); // same as any invalid candle
        }

        private const string ArticleJson = "{\"id\":\"0123456789abcdef\",\"kind\":\"NEWS\",\"source\":\"연합뉴스\",\"title\":\"제목\"," +
            "\"published_at\":\"2026-12-06T09:00:00+09:00\",\"url\":\"https://www.yna.co.kr/x\",\"filing_type\":null," +
            "\"paragraphs\":[\"하나\",\"둘\"],\"state\":\"LIVE\"}";

        [Test]
        public void ArticleDecodesAllFields()
        {
            var a = GatewayContract.Article(ArticleJson);
            Assert.That(a.Id, Is.EqualTo("0123456789abcdef")); Assert.That(a.IsFiling, Is.False);
            Assert.That(a.Source, Is.EqualTo("연합뉴스")); Assert.That(a.Title, Is.EqualTo("제목"));
            Assert.That(a.PublishedAt, Is.EqualTo(new DateTimeOffset(2026, 12, 6, 9, 0, 0, TimeSpan.FromHours(9))));
            Assert.That(a.Url, Is.EqualTo("https://www.yna.co.kr/x")); Assert.That(a.FilingType, Is.Null);
            Assert.That(a.Paragraphs, Is.EqualTo(new[] { "하나", "둘" })); Assert.That(a.State, Is.EqualTo(ArticleState.Live));
        }

        [Test]
        public void ArticleLiveWithoutParagraphsIsBodyUnavailable()
        {
            var json = ArticleJson.Replace("[\"하나\",\"둘\"]", "[]");
            Assert.That(GatewayContract.Article(json).State, Is.EqualTo(ArticleState.BodyUnavailable));
        }

        [Test]
        public void ArticleDecodesFilingAndBodyUnavailableStates()
        {
            var f = GatewayContract.Article(ArticleJson.Replace("\"NEWS\"", "\"FILING\"").Replace("null", "\"A001\"")
                .Replace("[\"하나\",\"둘\"]", "[]").Replace("\"LIVE\"", "\"FILING\""));
            Assert.That(f.IsFiling, Is.True); Assert.That(f.State, Is.EqualTo(ArticleState.Filing)); Assert.That(f.FilingType, Is.EqualTo("A001"));
            Assert.That(GatewayContract.Article(ArticleJson.Replace("\"LIVE\"", "\"BODY_UNAVAILABLE\"")).State, Is.EqualTo(ArticleState.BodyUnavailable));
        }

        [Test]
        public void ArticleRejectsMalformedShapes()
        {
            Assert.Throws<FormatException>(() => GatewayContract.Article(ArticleJson.Replace("\"state\":\"LIVE\"", "\"state\":\"LIVE\",\"extra\":1")));
            Assert.Throws<FormatException>(() => GatewayContract.Article(ArticleJson.Replace(",\"state\":\"LIVE\"", "")));
            Assert.Throws<FormatException>(() => GatewayContract.Article(ArticleJson.Replace("\"LIVE\"", "\"WAT\"")));
            Assert.Throws<FormatException>(() => GatewayContract.Article(ArticleJson.Replace("\"NEWS\"", "\"BLOG\"")));
            Assert.Throws<FormatException>(() => GatewayContract.Article(ArticleJson.Replace("0123456789abcdef", "XYZ")));
            Assert.Throws<FormatException>(() => GatewayContract.Article(ArticleJson.Replace("[\"하나\",\"둘\"]", "[1]")));
            Assert.Throws<FormatException>(() => GatewayContract.Article("not json"));
            Assert.Throws<FormatException>(() => GatewayContract.Article(""));
        }
    }
}
