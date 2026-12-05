using System;
using System.Globalization;
using SpatialTrading.Domain;
using SpatialTrading.Market;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpatialTrading.Components
{
    /// <summary>
    /// One news article, opened from a tapped headline. From the top: source chip and time (left of the close button),
    /// the title (22 mm, at most 3 lines), the body paragraphs of the current page, and a footer row: ◀ p/n ▶ (shown only
    /// when there is more than one page) and 원문 열기. The body is one TMP text in overflow mode Page: TMP's own layout of
    /// the body box decides the pages (no estimate, so nothing is cut off), re-measured on new content and on every resize,
    /// which keeps the page index where it can. Honest states: loading, body unavailable, and a filing (its type line instead of a body). The footer
    /// ends above the resize handle's grab square; every footer button is a 55 mm target.
    /// </summary>
    public sealed class ArticlePanel : HoloPanel
    {
        public enum Mode { None, Loading, Unavailable, Live, Filing }

        private const float TitleTextSize = 22f;
        private const float BodySize = 18f;
        private const float ChipW = 84f;
        private const float FooterH = 55f;
        private const float PageButtonW = 55f;
        private const float PageLabelW = 48f; // "10/12" at 16 mm
        private const float Gap = 6f;
        private static readonly TimeSpan Kst = TimeSpan.FromHours(9);

        [SerializeField] private SpatialCardGraphic _chip;
        [SerializeField] private TextMeshProUGUI _source;
        [SerializeField] private TextMeshProUGUI _time;
        [SerializeField] private TextMeshProUGUI _title;
        [SerializeField] private TextMeshProUGUI _body;
        [SerializeField] private Button _previous;
        [SerializeField] private Button _next;
        [SerializeField] private TextMeshProUGUI _pageLabel;
        [SerializeField] private Button _open;
        [SerializeField] private TextMeshProUGUI _openText;

        private Mode _mode;
        private NewsRowView _row;
        private ArticleDocument _doc;
        private PanelRect _rect;
        private bool _hasRect;
        private int _page;
        private int _pageCount = 1;
        private int _version;

        /// <summary>원문 열기 was pressed; the argument is the article's address (the owner checks it before opening).</summary>
        public event Action<string> OpenOriginalRequested;

        public Mode ShownState => _mode;
        /// <summary>Bumped on every Show*: with <see cref="Page"/> and the rect, the render identity of what is shown.</summary>
        public int Version => _version;
        public int Page => _page;
        public int PageCount => _pageCount;
        public string PageLabel => _pageLabel != null ? _pageLabel.text : string.Empty;
        public bool PageButtonsShown => _previous != null && _previous.gameObject.activeSelf;
        /// <summary>The address 원문 열기 opens: the article's, or the headline's while loading or unavailable.</summary>
        public string OriginalUrl => _doc != null ? _doc.Url : _row?.Url;

        protected override void Build()
        {
            _chip = Holo.Card(transform, "Source Chip", Color.clear, HoloStyle.Cyan, 1.5f, 5f);
            _source = Holo.Text(_chip.transform, "Source", Font, HoloStyle.MinText, HoloStyle.Cyan, TextAlignmentOptions.Midline);
            Holo.Stretch(_source);
            _source.margin = new Vector4(4f, 0f, 4f, 0f);
            _time = Holo.Text(transform, "Time", Font, HoloStyle.MinText, HoloStyle.Muted);
            _title = Holo.Text(transform, "Title", Font, TitleTextSize, HoloStyle.Ink, TextAlignmentOptions.TopLeft);
            _title.textWrappingMode = TextWrappingModes.Normal;
            _title.maxVisibleLines = 3;
            _title.lineSpacing = -6f;
            _body = Holo.Text(transform, "Body", Font, BodySize, HoloStyle.Ink, TextAlignmentOptions.TopLeft);
            _body.textWrappingMode = TextWrappingModes.Normal;
            _body.paragraphSpacing = 8f;
            _body.overflowMode = TextOverflowModes.Page; // pages by real layout: nothing is ever cut off
            _previous = FooterButton("Previous Page", "◀"); // ◀
            _next = FooterButton("Next Page", "▶");         // ▶
            _pageLabel = Holo.Text(transform, "Page", Font, HoloStyle.MinText, HoloStyle.Muted, TextAlignmentOptions.Center);
            _open = Holo.Button(transform, "Open Original");
            _openText = Label(_open, "OpenOriginalText", ArticleView.OpenOriginal, HoloStyle.MinText);
        }

        protected override void Wire()
        {
            Holo.OnClick(_previous, PreviousPage);
            Holo.OnClick(_next, NextPage);
            Holo.OnClick(_open, () =>
            {
                var url = OriginalUrl;
                if (!string.IsNullOrEmpty(url)) OpenOriginalRequested?.Invoke(url);
            });
        }

        private Button FooterButton(string name, string glyph)
        {
            var b = Holo.Button(transform, name);
            Label(b, name + " Glyph", glyph, BodySize);
            return b;
        }

        private TextMeshProUGUI Label(Button b, string name, string text, float size)
        {
            var t = Holo.Text(b.transform, name, Font, size, HoloStyle.Ink, TextAlignmentOptions.Midline);
            Holo.Stretch(t);
            t.margin = new Vector4(6f, 0f, 6f, 0f);
            t.text = text;
            return t;
        }

        public void ShowLoading(NewsRowView row, PanelRect rect)
        {
            _row = row; _doc = null; _mode = Mode.Loading;
            Begin(rect);
        }

        public void ShowUnavailable(NewsRowView row, PanelRect rect)
        {
            _row = row; _doc = null; _mode = Mode.Unavailable;
            Begin(rect);
        }

        public void Show(ArticleDocument doc, PanelRect rect)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
            _mode = doc.State == ArticleState.Filing || doc.IsFiling ? Mode.Filing
                : doc.State == ArticleState.BodyUnavailable || doc.Paragraphs.Count == 0 ? Mode.Unavailable : Mode.Live;
            Begin(rect);
        }

        private void Begin(PanelRect rect)
        {
            _version++;
            _page = 0;
            Relayout(rect);
        }

        /// <summary>Lays the current state out again at this size (a resize re-pages, keeping the page index if it still exists).</summary>
        public void Relayout(PanelRect rect)
        {
            EnsureBuilt();
            _rect = rect;
            _hasRect = true;
            Draw();
        }

        public void NextPage() => Turn(+1);
        public void PreviousPage() => Turn(-1);

        private void Turn(int step)
        {
            var page = Mathf.Clamp(_page + step, 0, _pageCount - 1);
            if (page == _page) return;
            _page = page;
            if (_hasRect) Draw();
        }

        private void Draw()
        {
            var size = Size(_rect);
            float w = size.x, h = size.y, inner = w - 2 * Pad;

            // Header: [source chip] time …… [×]
            var filing = _doc != null ? _doc.IsFiling : _row != null && _row.IsFiling;
            var accent = filing ? HoloStyle.Amber : HoloStyle.Cyan;
            Holo.Paint(_chip, HoloStyle.Alpha(accent, filing ? .16f : .06f), HoloStyle.Alpha(accent, filing ? .9f : .45f), 1.5f);
            _source.color = accent;
            _source.text = _doc != null ? (_doc.IsFiling ? "공시" : _doc.Source) : _row?.Tag ?? string.Empty;
            Holo.Place(_chip, Pad, Top + 2f, ChipW, HeaderH - 4f);
            _time.text = _doc != null ? TimeText(_doc.PublishedAt) : _row?.TimeText ?? string.Empty;
            Holo.Place(_time, Pad + ChipW + 10f, Top, w - CloseReserveMm - (Pad + ChipW + 10f), HeaderH);
            Rule(w, Top + HeaderH + 3f);

            // Title: full width under the close button, up to three lines.
            _title.text = _doc != null ? _doc.Title : _row?.Title ?? string.Empty;
            var titleLine = Holo.LineHeight(TitleTextSize) - 6f;
            var titleH = Mathf.Clamp(_title.GetPreferredValues(_title.text, inner, 0f).y + 2f, titleLine, 3 * titleLine);
            Holo.Place(_title, Pad, BodyTop, inner, titleH);

            // Footer: ends above the resize handle's grab square. 원문 열기 shares the row with the pager when it fits,
            // otherwise it takes its own row above it.
            var footerBottom = h - HoloStyle.HandleClearMm - 2f;
            var openW = Mathf.Max(FooterH, Holo.Width(_openText, _openText.text) + 20f);
            var pagerW = 2 * PageButtonW + PageLabelW + 2 * Gap;

            var bodyTop = BodyTop + titleH + Gap;
            switch (_mode)
            {
                case Mode.Loading: _body.color = HoloStyle.Muted; _body.text = ArticleView.Loading; break;
                case Mode.Unavailable: _body.color = HoloStyle.Muted; _body.text = ArticleView.Unavailable; break;
                case Mode.Filing:
                    _body.color = HoloStyle.Amber;
                    _body.text = ArticleView.FilingLine(_doc?.FilingType ?? _row?.FilingType ?? string.Empty);
                    break;
                case Mode.Live:
                    _body.color = HoloStyle.Ink;
                    _body.text = string.Join("\n", _doc.Paragraphs);
                    break;
                default: _body.text = string.Empty; break;
            }
            // Pages come from TMP's own layout of the body box (overflow mode Page), so no text is ever cut off. First pass
            // with one footer row; a second row only when the pager is needed and pager and 원문 열기 do not fit side by side.
            var twoRows = false;
            var bodyBottom = footerBottom - FooterH - Gap;
            Measure(bodyTop, bodyBottom, inner);
            if (_pageCount > 1 && pagerW + Gap + openW > inner)
            {
                twoRows = true;
                bodyBottom -= FooterH + Gap;
                Measure(bodyTop, bodyBottom, inner);
            }
            _page = Mathf.Clamp(_page, 0, _pageCount - 1);
            _body.pageToDisplay = _page + 1;

            var showPager = _pageCount > 1;
            var pagerY = footerBottom - FooterH;
            Holo.Show(_previous, showPager);
            Holo.Show(_next, showPager);
            Holo.Show(_pageLabel, showPager);
            if (showPager)
            {
                Holo.Place(_previous, Pad, pagerY, PageButtonW, FooterH);
                Holo.Place(_pageLabel, Pad + PageButtonW + Gap, pagerY, PageLabelW, FooterH);
                Holo.Place(_next, Pad + PageButtonW + Gap + PageLabelW + Gap, pagerY, PageButtonW, FooterH);
                _pageLabel.text = (_page + 1).ToString(CultureInfo.InvariantCulture) + "/" + _pageCount.ToString(CultureInfo.InvariantCulture);
                _previous.interactable = _page > 0;
                _next.interactable = _page < _pageCount - 1;
            }
            else _pageLabel.text = string.Empty;
            var openY = twoRows ? pagerY - Gap - FooterH : pagerY;
            Holo.Place(_open, Pad + inner - Mathf.Min(openW, inner), openY, Mathf.Min(openW, inner), FooterH);
            _open.interactable = GatewayStreamContract.AllowedArticleUrl(OriginalUrl);
        }

        /// <summary>Places the body box (at least one line tall) and lays its text out now to count TMP's pages.</summary>
        private void Measure(float bodyTop, float bodyBottom, float inner)
        {
            Holo.Place(_body, Pad, bodyTop, inner, Mathf.Max(Holo.LineHeight(BodySize), bodyBottom - bodyTop));
            _body.pageToDisplay = 1;
            _body.ForceMeshUpdate(true, true);
            _pageCount = Math.Max(1, _body.textInfo.pageCount);
        }

        /// <summary>The characters TMP laid out on page <paramref name="page"/> (0-based), by each character's own page
        /// number, which is what Page mode shows (the page ranges in textInfo.pageInfo overshoot into the next line).</summary>
        public string PageText(int page)
        {
            var info = _body != null ? _body.textInfo : null;
            if (info == null || page < 0 || page >= _pageCount) return string.Empty;
            var sb = new System.Text.StringBuilder();
            for (var i = 0; i < info.characterCount; i++)
            {
                var c = info.characterInfo[i];
                if (c.pageNumber == page) sb.Append(_body.text, c.index, c.stringLength);
            }
            return sb.ToString();
        }

        private static string TimeText(DateTimeOffset at)
        {
            var t = at.ToOffset(Kst);
            var today = DateTimeOffset.UtcNow.ToOffset(Kst).Date;
            return t.ToString(t.Date == today ? "HH:mm" : "MM/dd HH:mm", CultureInfo.InvariantCulture);
        }
    }
}
