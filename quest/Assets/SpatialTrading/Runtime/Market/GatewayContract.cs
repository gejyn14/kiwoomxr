using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SpatialTrading.Domain;

namespace SpatialTrading.Market
{
    /// <summary>Strict gateway wire decoding. No broker fields, reflection deserialization or numeric coercion.</summary>
    public static class GatewayContract
    {
        public static Observation<QuoteSnapshot> Quote(string json, string code, Guid correlation)
        {
            var root = Read(json, code, correlation); var value = Required(root, "value");
            QuoteSnapshot quote = null;
            if (value.Type != JTokenType.Null)
            {
                var item = Object(value, "last_price", "change", "change_percent", "volume");
                quote = new QuoteSnapshot(code, Money(item, "last_price"), Money(item, "change"),
                    Money(item, "change_percent"), Quantity(item, "volume"));
            }
            return Wrap(root, quote);
        }

        public static Observation<CandleSeries> Candles(string json, string code, Guid correlation)
        {
            var root = Read(json, code, correlation); var value = Required(root, "value");
            CandleSeries series = null;
            if (value.Type != JTokenType.Null)
            {
                var item = Object(value, "interval", "adjustment", "complete_history", "candles");
                var bars = new List<Candle>();
                foreach (var token in Array(item, "candles"))
                {
                    // "reference" (the broker's prior-day reference price) is optional: older payloads omit the key.
                    var bar = token is JObject raw && raw.ContainsKey("reference")
                        ? Object(token, "period_key", "open", "high", "low", "close", "volume", "complete", "reference")
                        : Object(token, "period_key", "open", "high", "low", "close", "volume", "complete");
                    bars.Add(new Candle(Text(bar, "period_key"), Price(bar, "open"), Price(bar, "high"),
                        Price(bar, "low"), Price(bar, "close"), Quantity(bar, "volume"), Boolean(bar, "complete", true), bar.ContainsKey("reference") ? Money(bar, "reference") : null));
                }
                series = new CandleSeries(code, Text(item, "interval"), bars, Text(item, "adjustment"),
                    Boolean(item, "complete_history", false).Value);
            }
            return Wrap(root, series);
        }

        public static Observation<OrderBookSnapshot> Book(string json, string code, Guid correlation)
        {
            var root = Read(json, code, correlation); var value = Required(root, "value");
            OrderBookSnapshot book = null;
            if (value.Type != JTokenType.Null)
            {
                var item = Object(value, "asks", "bids");
                book = new OrderBookSnapshot(code, Levels(item, "asks"), Levels(item, "bids"));
            }
            return Wrap(root, book);
        }

        public static Observation<BalanceSnapshot> Balance(string json, Guid correlation)
        {
            var root = Read(json, "ACCOUNT", correlation); var value = Required(root, "value");
            BalanceSnapshot balance = null;
            if (value.Type != JTokenType.Null)
            {
                var item = Object(value, "account", "total_evaluation", "total_profit", "total_profit_rate", "orderable_cash", "holdings");
                var account = Text(item, "account");
                if (!Regex.IsMatch(account, @"^[0-9]{3}\*+[0-9]{2}$")) throw Invalid(); // an unmasked account number is dropped
                var holdings = new List<Holding>();
                foreach (var token in Array(item, "holdings"))
                {
                    var h = Object(token, "code", "name", "quantity", "average_price", "current_price", "profit", "profit_rate");
                    var code = Text(h, "code");
                    if (!Regex.IsMatch(code, @"^[0-9]{6}$")) throw Invalid();
                    holdings.Add(new Holding(code, Text(h, "name"), Quantity(h, "quantity") ?? throw Invalid(),
                        Money(h, "average_price"), Money(h, "current_price"), Money(h, "profit"), Money(h, "profit_rate")));
                }
                balance = new BalanceSnapshot(account, Money(item, "total_evaluation"), Money(item, "total_profit"),
                    Money(item, "total_profit_rate"), Money(item, "orderable_cash"), holdings);
            }
            return Wrap(root, balance, DataOrigin.Kiwoom);
        }

        public static Observation<NewsFeed> News(string json, Guid correlation)
        {
            var root = Read(json, "NEWS", correlation, "NEWS"); var value = Required(root, "value");
            NewsFeed feed = null;
            if (value.Type != JTokenType.Null)
            {
                var items = new List<NewsItem>();
                foreach (var token in Array(Object(value, "items"), "items"))
                {
                    // "id" and "url" arrive together (both strings or both null); older gateways omit both keys.
                    var n = token is JObject rawItem && rawItem.ContainsKey("id")
                        ? Object(token, "kind", "source", "title", "published_at", "mentions", "filing_type", "id", "url")
                        : Object(token, "kind", "source", "title", "published_at", "mentions", "filing_type");
                    string id = null, url = null;
                    if (n.ContainsKey("id"))
                    {
                        id = Text(n, "id", true); url = Text(n, "url", true);
                        if (id == null != (url == null)) throw Invalid();
                        if (id != null && (!Regex.IsMatch(id, @"^[0-9a-f]{16}$") || !url.StartsWith("https://", StringComparison.Ordinal))) throw Invalid();
                    }
                    var kind = Text(n, "kind");
                    if (kind != "NEWS" && kind != "FILING") throw Invalid();
                    var mentions = new List<string>();
                    foreach (var m in Array(n, "mentions"))
                    {
                        // A stock code (6 digits) or the index code (3 digits, e.g. 코스피 001).
                        if (m.Type != JTokenType.String || !Regex.IsMatch(m.Value<string>(), @"^([0-9]{6}|[0-9]{3})$")) throw Invalid();
                        mentions.Add(m.Value<string>());
                    }
                    items.Add(new NewsItem(kind == "FILING", Text(n, "source"), Text(n, "title"),
                        Time(n, "published_at") ?? throw Invalid(), mentions, Text(n, "filing_type", true), id, url));
                }
                feed = new NewsFeed(items);
            }
            return Wrap(root, feed, DataOrigin.News);
        }

        /// <summary>One article from <c>GET /v1/news/{id}/article</c>: exactly the nine gateway fields.</summary>
        public static ArticleDocument Article(string json)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > 2 * 1024 * 1024) throw Invalid();
            try
            {
                JToken parsed;
                using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, MaxDepth = 8 })
                {
                    parsed = JToken.ReadFrom(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                    if (reader.Read()) throw Invalid();
                }
                var a = Object(parsed, "id", "kind", "source", "title", "published_at", "url", "filing_type", "paragraphs", "state");
                var id = Text(a, "id");
                var kind = Text(a, "kind");
                var url = Text(a, "url");
                if (!Regex.IsMatch(id, @"^[0-9a-f]{16}$") || kind != "NEWS" && kind != "FILING" ||
                    !url.StartsWith("https://", StringComparison.Ordinal)) throw Invalid();
                var paragraphs = new List<string>();
                foreach (var p in Array(a, "paragraphs"))
                {
                    if (p.Type != JTokenType.String) throw Invalid();
                    paragraphs.Add(p.Value<string>());
                }
                if (paragraphs.Count > 40) throw Invalid();
                ArticleState state;
                switch (Text(a, "state"))
                {
                    case "LIVE": state = paragraphs.Count == 0 ? ArticleState.BodyUnavailable : ArticleState.Live; break;
                    case "BODY_UNAVAILABLE": state = ArticleState.BodyUnavailable; break;
                    case "FILING": state = ArticleState.Filing; break;
                    default: throw Invalid();
                }
                return new ArticleDocument(id, kind == "FILING", Text(a, "source"), Text(a, "title"),
                    Time(a, "published_at") ?? throw Invalid(), url, Text(a, "filing_type", true), paragraphs, state);
            }
            catch (Exception error) when (error is JsonException || error is ArgumentException) { throw Invalid(); }
        }

        private static JObject Read(string json, string code, Guid correlation, string origin = "KIWOOM")
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > 2 * 1024 * 1024 || correlation == Guid.Empty)
                throw Invalid();
            try
            {
                using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, MaxDepth = 32 })
                {
                    var root = Object(JToken.ReadFrom(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error }),
                        "instrument_code", "state", "origin", "value", "received_at", "source_at", "reason", "correlation_id");
                    if (reader.Read() || Text(root, "instrument_code") != code || Text(root, "origin") != origin ||
                        !Guid.TryParseExact(Text(root, "correlation_id"), "D", out var actual) || actual != correlation) throw Invalid();
                    return root;
                }
            }
            catch (JsonException) { throw Invalid(); }
        }

        private static Observation<T> Wrap<T>(JObject root, T value, DataOrigin origin = DataOrigin.Kiwoom) where T : class
        {
            var text = Text(root, "state");
            if (!Enum.TryParse(text, true, out DataState state) || !Enum.IsDefined(typeof(DataState), state) ||
                state.ToString().ToUpperInvariant() != text) throw Invalid();
            return new Observation<T>(value, state, origin, Time(root, "received_at"),
                Time(root, "source_at"), Text(root, "reason", true));
        }

        private static IEnumerable<BookLevel> Levels(JObject item, string name)
        {
            var result = new List<BookLevel>();
            foreach (var token in Array(item, name))
            {
                var level = Object(token, "rank", "price", "quantity"); var rank = Required(level, "rank");
                if (rank.Type != JTokenType.Integer || !int.TryParse(rank.ToString(), out var number)) throw Invalid();
                result.Add(new BookLevel(number, Money(level, "price"), Quantity(level, "quantity")));
            }
            return result;
        }

        internal static JObject Object(JToken token, params string[] names)
        {
            if (!(token is JObject obj) || obj.Count != names.Length) throw Invalid();
            foreach (var name in names) Required(obj, name);
            return obj;
        }
        internal static JToken Required(JObject obj, string name) => obj.TryGetValue(name, StringComparison.Ordinal, out var token) ? token : throw Invalid();
        private static JArray Array(JObject obj, string name) => Required(obj, name) is JArray array ? array : throw Invalid();
        internal static string Text(JObject obj, string name, bool nullable = false)
        {
            var token = Required(obj, name);
            if (nullable && token.Type == JTokenType.Null) return null;
            if (token.Type != JTokenType.String) throw Invalid();
            return token.Value<string>();
        }
        private static bool? Boolean(JObject obj, string name, bool nullable)
        {
            var token = Required(obj, name);
            if (nullable && token.Type == JTokenType.Null) return null;
            if (token.Type != JTokenType.Boolean) throw Invalid();
            return token.Value<bool>();
        }
        private static decimal? Money(JObject obj, string name) => FinancialDecimal.ParseOptional(Text(obj, name, true));
        private static decimal Price(JObject obj, string name) => Money(obj, name) ?? throw Invalid();
        private static long? Quantity(JObject obj, string name)
        {
            var text = Text(obj, name, true);
            if (text == null) return null;
            if (!Regex.IsMatch(text, @"^[0-9]+$") || !long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) throw Invalid();
            return value;
        }
        private static DateTimeOffset? Time(JObject obj, string name)
        {
            var text = Text(obj, name, true);
            if (text == null) return null;
            if (!Regex.IsMatch(text, @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$") ||
                !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) throw Invalid();
            return time;
        }
        internal static FormatException Invalid() => new FormatException("INVALID_FINANCIAL_CONTRACT");
    }
}
