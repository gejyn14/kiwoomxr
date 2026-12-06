using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SpatialTrading.Domain;

namespace SpatialTrading.Components
{
    /// <summary>Shared number and status formatting. Pure: decimal math only, InvariantCulture, no Unity API.</summary>
    static class ViewFormat
    {
        public const string None = "—";
        const string Minus = "−";

        public static string Number(decimal v) => v.ToString("#,##0.########", CultureInfo.InvariantCulture);

        public static string Number(decimal? v) => v.HasValue ? Number(v.Value) : None;

        public static string Signed(decimal v) => v > 0m ? "+" + Number(v) : v < 0m ? Minus + Number(-v) : "0";

        public static string SignedPercent(decimal p)
        {
            var r = Math.Round(p, 2, MidpointRounding.AwayFromZero);
            var s = Math.Abs(r).ToString("0.00", CultureInfo.InvariantCulture) + "%";
            return r > 0m ? "+" + s : r < 0m ? Minus + s : s;
        }

        /// <summary>"−1,200 (−0.53%)"; the percent part is left out when it is not known.</summary>
        public static string Change(decimal? change, decimal? percent)
        {
            if (change == null) return None;
            return percent == null ? Signed(change.Value) : Signed(change.Value) + " (" + SignedPercent(percent.Value) + ")";
        }

        /// <summary>LIVE, "장 마감" after the close, otherwise the upper-case state (e.g. DISCONNECTED).</summary>
        public static string Badge(DataState state, string reason)
        {
            if (reason == StatusText.MarketClosed) return StatusText.State(state, reason);
            return state.ToString().ToUpperInvariant();
        }

        /// <summary>Badge of an observation: synthetic data always reads "SYNTHETIC · 합성 예시", never its state.</summary>
        public static string Badge<T>(Observation<T> o) where T : class =>
            IsSynthetic(o) ? StatusText.Synthetic : Badge(o?.State ?? DataState.Unavailable, o?.Reason);

        public static bool IsSynthetic<T>(Observation<T> o) where T : class => o?.Origin == DataOrigin.Synthetic;

        public static string Join(params string[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));
    }

    public sealed class BookRowView
    {
        public string PriceText { get; }
        public string QuantityText { get; }
        public double BarRatio { get; }
        public BookRowView(string priceText, string quantityText, double barRatio)
        { PriceText = priceText; QuantityText = quantityText; BarRatio = barRatio; }
    }

    public sealed class OrderBookView
    {
        public string Title { get; }
        public string Status { get; }
        public string Hint { get; }
        public bool IsIndex { get; }
        public string Placeholder { get; }
        public IReadOnlyList<BookRowView> Asks { get; }
        public IReadOnlyList<BookRowView> Bids { get; }
        public string LastPriceText { get; }
        public string BidShareText { get; }

        OrderBookView(string title, string status, string hint, bool isIndex, string placeholder,
            IReadOnlyList<BookRowView> asks, IReadOnlyList<BookRowView> bids, string last, string share)
        {
            Title = title; Status = status; Hint = hint; IsIndex = isIndex; Placeholder = placeholder;
            Asks = asks; Bids = bids; LastPriceText = last; BidShareText = share;
        }

        public static OrderBookView From(Observation<OrderBookSnapshot> book, Observation<QuoteSnapshot> quote,
            int depth, InstrumentRef instrument, string market)
        {
            if (instrument == null) throw new ArgumentNullException(nameof(instrument));
            if (depth < 1) depth = 1;
            var title = "호가 · " + instrument.DisplayName + (string.IsNullOrEmpty(market) ? "" : " " + market);
            var empty = new List<BookRowView>().AsReadOnly();
            if (instrument.Kind == InstrumentKind.Index)
                return new OrderBookView(title, ViewFormat.Join(market, "지수"), string.Empty, true, "지수 · 호가 없음",
                    empty, empty, ViewFormat.None, ViewFormat.None);

            var last = ViewFormat.Number(quote?.Value?.LastPrice);
            var snap = book?.Value;
            var reason = book?.Reason;
            var status = ViewFormat.Join(ViewFormat.Badge(book), market, "상위 " + depth + "호가");
            // A quote that is not plainly live gets its own label, unless it says the same "synthetic" as the book.
            var quoteSynthetic = ViewFormat.IsSynthetic(quote);
            if (quote?.Value != null && (quote.State != DataState.Live || quoteSynthetic) && !(quoteSynthetic && ViewFormat.IsSynthetic(book)))
                status += " · 시세 " + ViewFormat.Badge(quote);
            var hint = StatusText.Hint(reason);

            // Levels by rank; missing ranks stay as placeholder rows so the grid keeps its shape.
            var askQ = new long?[depth]; var askP = new decimal?[depth];
            var bidQ = new long?[depth]; var bidP = new decimal?[depth];
            if (snap != null)
            {
                foreach (var l in snap.Asks.Where(l => l.Rank >= 1 && l.Rank <= depth)) { askQ[l.Rank - 1] = l.Quantity; askP[l.Rank - 1] = l.Price; }
                foreach (var l in snap.Bids.Where(l => l.Rank >= 1 && l.Rank <= depth)) { bidQ[l.Rank - 1] = l.Quantity; bidP[l.Rank - 1] = l.Price; }
            }
            long max = 0, askSum = 0, bidSum = 0;
            for (var i = 0; i < depth; i++)
            {
                askSum += askQ[i] ?? 0; bidSum += bidQ[i] ?? 0;
                max = Math.Max(max, Math.Max(askQ[i] ?? 0, bidQ[i] ?? 0));
            }
            BookRowView Row(decimal? p, long? q) => new BookRowView(ViewFormat.Number(p),
                q.HasValue ? q.Value.ToString("#,##0", CultureInfo.InvariantCulture) : ViewFormat.None,
                max > 0 && q.HasValue ? (double)q.Value / max : 0d);
            var asks = new List<BookRowView>();
            for (var i = depth - 1; i >= 0; i--) asks.Add(Row(askP[i], askQ[i])); // highest price on top
            var bids = new List<BookRowView>();
            for (var i = 0; i < depth; i++) bids.Add(Row(bidP[i], bidQ[i]));

            var total = askSum + bidSum;
            var share = total == 0 ? ViewFormat.None
                : "매수 " + Math.Round((decimal)bidSum * 100m / total, 0, MidpointRounding.AwayFromZero)
                    .ToString("0", CultureInfo.InvariantCulture) + "%";
            return new OrderBookView(title, status, hint, false, null, asks.AsReadOnly(), bids.AsReadOnly(), last, share);
        }
    }

    public sealed class ChartHeaderView
    {
        public string Title { get; }
        public string PriceText { get; }
        public string ChangeText { get; }
        public string Status { get; }
        /// <summary>Sign of the day-over-day change: -1, 0 or 1; 0 when the change cannot be computed. Not used for colour (single-cyan rule); kept for tests and as the sign of the change.</summary>
        public int Direction { get; }

        ChartHeaderView(string title, string price, string change, string status, int direction)
        { Title = title; PriceText = price; ChangeText = change; Status = status; Direction = direction; }

        /// <summary>
        /// Prefers the quote, but only when it comes from the series' own market (<paramref name="market"/> equals
        /// <paramref name="quoteMarket"/>): in NXT hours the quote is NXT while the daily series stays KRX, and a KRX
        /// header must never borrow the NXT price or its LIVE label. Otherwise (and when the gateway keeps quotes
        /// UNAVAILABLE after the close) the price is the last candle close and the change is last close minus the previous
        /// candle close, both honestly from the series; the status then carries the series' own state label. No change is
        /// shown when it cannot be computed. Synthetic data reads "SYNTHETIC · 합성 예시".
        /// </summary>
        public static ChartHeaderView From(InstrumentRef instrument, Observation<CandleSeries> series,
            Observation<QuoteSnapshot> quote, string interval, string market, string quoteMarket)
        {
            if (instrument == null) throw new ArgumentNullException(nameof(instrument));
            var q = quote?.Value;
            var candles = series?.Value?.Candles;
            string price, change, badge;
            decimal? delta = null;
            DataState state; string reason;
            if (q != null && q.LastPrice.HasValue && market == quoteMarket)
            {
                price = ViewFormat.Number(q.LastPrice);
                change = ViewFormat.Change(q.Change, q.ChangePercent);
                delta = q.Change;
                state = quote.State; reason = quote.Reason;
                badge = ViewFormat.Badge(quote);
            }
            else
            {
                state = series?.State ?? DataState.Unavailable; reason = series?.Reason;
                badge = ViewFormat.IsSynthetic(series) ? StatusText.Synthetic : ViewFormat.Badge(state, reason);
                if (candles != null && candles.Count > 0)
                {
                    var c = candles[candles.Count - 1].Close;
                    price = ViewFormat.Number(c);
                    // The broker's own prior-day reference wins; otherwise the previous candle's close.
                    var reference = candles[candles.Count - 1].Reference
                        ?? (candles.Count > 1 ? candles[candles.Count - 2].Close : (decimal?)null);
                    if (reference.HasValue)
                    {
                        delta = c - reference.Value;
                        change = ViewFormat.Change(delta, reference.Value > 0m ? delta * 100m / reference.Value : (decimal?)null);
                    }
                    else change = ViewFormat.None;
                }
                else { price = ViewFormat.None; change = ViewFormat.None; }
            }
            var status = ViewFormat.Join(badge, market, interval);
            return new ChartHeaderView(instrument.DisplayName, price, change, status, delta.HasValue ? Math.Sign(delta.Value) : 0);
        }
    }

    public sealed class WatchlistRowView
    {
        public InstrumentRef Instrument { get; }
        public string Name { get; }
        public string PriceText { get; }
        public string ChangeText { get; }
        /// <summary>Sign of the change. Not used for colour (single-cyan rule); kept for tests and as the sign of the change.</summary>
        public int Direction { get; }
        public string Status { get; }
        public IReadOnlyList<decimal> Spark { get; }
        public bool Selected { get; }
        public WatchlistRowView(InstrumentRef instrument, string name, string priceText, string changeText, int direction,
            string status, IReadOnlyList<decimal> spark, bool selected)
        {
            Instrument = instrument; Name = name; PriceText = priceText; ChangeText = changeText;
            Direction = direction; Status = status; Spark = spark; Selected = selected;
        }
    }

    public static class WatchlistView
    {
        /// <summary>One row per instrument in the given order; every figure comes from the daily chart header so the list and the chart never disagree.</summary>
        public static IReadOnlyList<WatchlistRowView> From(IReadOnlyList<InstrumentRef> instruments,
            Func<string, Observation<CandleSeries>> daily, Func<string, Observation<QuoteSnapshot>> quote,
            Func<string, string> dailyMarket, Func<string, string> quoteMarket, InstrumentRef selected, int sparkCount = 20)
        {
            if (instruments == null) throw new ArgumentNullException(nameof(instruments));
            var rows = new List<WatchlistRowView>();
            foreach (var i in instruments)
            {
                var series = daily(i.Code);
                var h = ChartHeaderView.From(i, series, quote(i.Code), "1D", dailyMarket(i.Code), quoteMarket(i.Code));
                var candles = series?.Value?.Candles;
                var spark = candles == null ? new List<decimal>()
                    : candles.Skip(Math.Max(0, candles.Count - sparkCount)).Select(c => c.Close).ToList();
                rows.Add(new WatchlistRowView(i, h.Title, h.PriceText, h.ChangeText, h.Direction, h.Status,
                    spark.AsReadOnly(), selected != null && selected.Code == i.Code));
            }
            return rows.AsReadOnly();
        }
    }

    public sealed class NewsRowView
    {
        public string Tag { get; }
        public bool IsFiling { get; }
        public string Title { get; }
        public string TimeText { get; }
        public string Id { get; }
        public string Url { get; }
        public string FilingType { get; }
        public NewsRowView(string tag, bool isFiling, string title, string timeText,
            string id = null, string url = null, string filingType = null)
        { Tag = tag; IsFiling = isFiling; Title = title; TimeText = timeText; Id = id; Url = url; FilingType = filingType; }
    }

    /// <summary>Copy for the article panel.</summary>
    public static class ArticleView
    {
        public const string Loading = "본문 불러오는 중";
        public const string Unavailable = "본문을 불러오지 못했습니다 · 원문 열기로 보세요";
        public const string OpenOriginal = "원문 열기";
        public const string FilingWithoutType = "공시 · 원문 열기로 보세요";

        /// <summary>The filing line: "공시 · {type}", or a pointer to the original when the filing name carried no type.</summary>
        public static string FilingLine(string type) =>
            string.IsNullOrWhiteSpace(type) ? FilingWithoutType : "공시 · " + type;
    }

    public static class NewsView
    {
        static readonly TimeSpan Kst = TimeSpan.FromHours(9);

        /// <summary>Honesty label for the feed, so an unavailable feed reads differently from an empty one.</summary>
        public static string Status(Observation<NewsFeed> feed) => StatusText.State(feed);

        /// <summary>
        /// Items mentioning the selected code first, newest first inside each group. "Today" for the time text is the
        /// caller's <paramref name="now"/> (compared in KST), never the receipt time, so stale items read as dates.
        /// </summary>
        public static IReadOnlyList<NewsRowView> Rank(Observation<NewsFeed> feed, string selectedCode, DateTimeOffset now, int max = 8)
        {
            var items = feed?.Value?.Items;
            if (items == null || items.Count == 0 || max <= 0) return new List<NewsRowView>().AsReadOnly();
            var today = now.ToOffset(Kst).Date;
            bool Hit(NewsItem i) => selectedCode != null && i.Mentions.Contains(selectedCode);
            return items.OrderByDescending(Hit).ThenByDescending(i => i.PublishedAt).Take(max)
                .Select(i =>
                {
                    var t = i.PublishedAt.ToOffset(Kst);
                    var time = t.Date == today ? t.ToString("HH:mm", CultureInfo.InvariantCulture)
                                               : t.ToString("MM/dd", CultureInfo.InvariantCulture);
                    return new NewsRowView(i.IsFiling ? "공시" : i.Source, i.IsFiling, i.Title, time, i.Id, i.Url, i.FilingType);
                }).ToList().AsReadOnly();
        }
    }

    public sealed class BalanceRowView
    {
        public string Text { get; }
        public string ProfitText { get; }
        public BalanceRowView(string text, string profitText) { Text = text; ProfitText = profitText; }
    }

    public sealed class BalanceView
    {
        public string AccountText { get; }
        public string Status { get; }
        public bool IsEmpty { get; }
        public string EmptyText { get; }
        public string OrderableText { get; }
        public string TotalText { get; }
        public IReadOnlyList<BalanceRowView> Rows { get; }

        BalanceView(string account, string status, bool isEmpty, string emptyText, string orderable, string total,
            IReadOnlyList<BalanceRowView> rows)
        { AccountText = account; Status = status; IsEmpty = isEmpty; EmptyText = emptyText; OrderableText = orderable; TotalText = total; Rows = rows; }

        public static BalanceView From(Observation<BalanceSnapshot> balance)
        {
            var b = balance?.Value;
            var state = balance?.State ?? DataState.Unavailable;
            var status = ViewFormat.Badge(balance);
            if (b == null)
                return new BalanceView("", status, true, StatusText.State(state, balance?.Reason), "주문가능 " + ViewFormat.None,
                    ViewFormat.None, new List<BalanceRowView>().AsReadOnly());
            var rows = b.Holdings.Select(h => new BalanceRowView(
                h.Name + " " + h.Quantity.ToString("#,##0", CultureInfo.InvariantCulture) + "주 · 평단 " + ViewFormat.Number(h.AveragePrice),
                ViewFormat.Change(h.Profit, h.ProfitRate))).ToList().AsReadOnly();
            var orderable = "주문가능 " + (b.OrderableCash.HasValue ? ViewFormat.Number(b.OrderableCash) + "원" : ViewFormat.None);
            return new BalanceView("계좌 " + b.Account, status, rows.Count == 0, rows.Count == 0 ? "보유 종목 없음" : null, orderable,
                ViewFormat.Number(b.TotalEvaluation) + " " + ViewFormat.Change(b.TotalProfit, b.TotalProfitRate), rows);
        }
    }

    public sealed class OrderTypeButtonView
    {
        public OrderType Type { get; }
        public string Label { get; }
        public bool Enabled { get; }
        public bool Selected { get; }
        public string Reason { get; }
        public OrderTypeButtonView(OrderType type, string label, bool enabled, bool selected, string reason)
        { Type = type; Label = label; Enabled = enabled; Selected = selected; Reason = reason; }
    }

    public sealed class OrderView
    {
        static readonly OrderType[] Order =
            { OrderType.Limit, OrderType.Market, OrderType.BestLimit, OrderType.PriorityLimit, OrderType.Conditional };

        public IReadOnlyList<OrderTypeButtonView> Types { get; }
        public string PriceText { get; }
        /// <summary>Glyph-free labels for renderers whose font lacks 🔒; the lock state is in the bools below.</summary>
        public string QuantityLabel => "1주";
        public string SellTabLabel => "매도";
        public bool QuantityLocked { get; }
        public bool SellLocked { get; }
        public string QuantityText => QuantityLocked ? QuantityLabel + " 🔒" : QuantityLabel;
        public string SellTabText => SellLocked ? SellTabLabel + " 🔒" : SellTabLabel;
        public bool PrepareEnabled { get; }
        public string LockReason { get; }
        public string Badge { get; }

        OrderView(IReadOnlyList<OrderTypeButtonView> types, string price, bool prepare, string lockReason, string badge,
            bool quantityLocked, bool sellLocked)
        {
            Types = types; PriceText = price; PrepareEnabled = prepare; LockReason = lockReason; Badge = badge;
            QuantityLocked = quantityLocked; SellLocked = sellLocked;
        }

        static Tuple<string, string> Stale<T>(Observation<T> o, string what) where T : class
        {
            if (ViewFormat.IsSynthetic(o)) return Tuple.Create(StatusText.Synthetic, what + " 합성 예시 · 주문 준비 불가");
            var st = o?.State ?? DataState.Unavailable;
            if (st == DataState.Live || st == DataState.Delayed) return null;
            return Tuple.Create(ViewFormat.Badge(st, o?.Reason), what + " " + StatusText.State(st, o?.Reason));
        }

        /// <summary>
        /// A limit order prices at the best ask of the book; every other type needs a last price (the optional quote)
        /// as its reference, exactly as <see cref="OrderTicket.TryPrepare"/> does.
        /// </summary>
        public static OrderView From(OrderTicket ticket, Observation<OrderBookSnapshot> book, TradingSession session,
            Observation<QuoteSnapshot> quote = null)
        {
            if (ticket == null) throw new ArgumentNullException(nameof(ticket));
            var locked = ticket.State == TicketState.Locked;
            var types = Order.Select(t => new OrderTypeButtonView(t, OrderTypeTable.DisplayName(t),
                !locked && OrderTypeTable.Enabled(t, session), ticket.Type == t,
                locked ? ticket.LockReason : OrderTypeTable.DisabledReason(t, session))).ToList().AsReadOnly();
            var ask1 = book?.Value?.Asks.FirstOrDefault(l => l.Rank == 1);
            decimal? bestAsk = ask1 != null && ask1.Price > 0m ? ask1.Price : null;
            var lastPrice = quote?.Value?.LastPrice;
            var price = ticket.Type == OrderType.Limit ? ViewFormat.Number(bestAsk) : OrderTypeTable.DisplayName(ticket.Type);
            var refOk = ticket.Type == OrderType.Limit ? bestAsk > 0m : lastPrice > 0m;
            // The book (and the quote for non-limit types) must be Live or Delayed; otherwise the state is the reason.
            // Synthetic (preview) data never prepares an order, whichever of the book or the quote it is.
            var synthetic = ViewFormat.IsSynthetic(book) ? Stale(book, "호가")
                : ViewFormat.IsSynthetic(quote) ? Stale(quote, "시세") : null;
            var bad = synthetic ?? Stale(book, "호가") ?? (ticket.Type == OrderType.Limit ? null : Stale(quote, "시세"));
            var prepare = !locked && ticket.HasSelection && OrderTypeTable.Enabled(ticket.Type, session) && refOk && bad == null;
            var badge = ticket.State == TicketState.Preflight ? "PREFLIGHT" : locked ? "LOCKED" : "READY";
            var lockReason = ticket.LockReason;
            if (!locked && bad != null) { badge = bad.Item1; lockReason = bad.Item2; }
            if (synthetic != null) badge = synthetic.Item1; // a locked ticket keeps its reason; the badge names the data
            // The ticket fixes the quantity at 1 share; sell is locked by the ticket.
            return new OrderView(types, price, prepare, lockReason, badge, quantityLocked: true, sellLocked: ticket.SellLocked);
        }
    }

    /// <summary>What the menu needs to know about the gateway link, copied out of the live state.</summary>
    public readonly struct LinkSnapshot
    {
        public readonly bool Preview;
        public readonly bool Streaming;
        public readonly string LinkReason;
        public readonly string BrokerReason;
        public readonly bool HeartbeatLost;
        public readonly double? HeartbeatAgeSeconds;

        public LinkSnapshot(bool preview, bool streaming, string linkReason, string brokerReason, bool heartbeatLost, double? heartbeatAgeSeconds)
        {
            Preview = preview;
            Streaming = streaming;
            LinkReason = linkReason;
            BrokerReason = brokerReason;
            HeartbeatLost = heartbeatLost;
            HeartbeatAgeSeconds = heartbeatAgeSeconds;
        }
    }

    public enum StatusDot { Live, Pending, Off }

    /// <summary>The menu's two link status lines. Pure.</summary>
    public static class MenuStatus
    {
        public const string PreviewText = "미리보기 · 게이트웨이 없음";
        public const string GatewayDown = "게이트웨이 연결 끊김";
        public const string GatewayConnecting = "게이트웨이 연결 중";
        public const string GatewayUp = "게이트웨이 연결됨";
        public const string KiwoomUnknown = "키움 알 수 없음";
        public const string KiwoomDown = "키움 연결 끊김";

        public static (string text, StatusDot dot) Gateway(LinkSnapshot s)
        {
            if (s.Preview) return (PreviewText, StatusDot.Off);
            if (s.LinkReason != null || s.HeartbeatLost || !s.Streaming) return (GatewayDown, StatusDot.Off);
            if (s.HeartbeatAgeSeconds == null) return (GatewayConnecting, StatusDot.Pending);
            return (GatewayUp, StatusDot.Live);
        }

        public static (string text, StatusDot dot) Kiwoom(LinkSnapshot s)
        {
            if (Gateway(s).dot != StatusDot.Live) return (KiwoomUnknown, StatusDot.Off);
            if (s.BrokerReason != null) return (KiwoomDown, StatusDot.Off);
            var age = (long)Math.Floor(Math.Max(0d, s.HeartbeatAgeSeconds.Value));
            return ("키움 연결됨 · " + age.ToString(CultureInfo.InvariantCulture) + "초 전", StatusDot.Live);
        }
    }
}
