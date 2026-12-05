using System;
using System.Collections.Generic;
using SpatialTrading.Domain;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpatialTrading.Components
{
    /// <summary>
    /// News list: source tag and time on the left, the headline (up to two lines) on the right. Filing tags are amber.
    /// The number of rows follows the panel height; pass <see cref="RowsFor"/> as the max to <see cref="NewsView.Rank"/>.
    /// The header carries <see cref="NewsView.Status"/> so an unavailable feed reads differently from an empty one; a label
    /// too long for the room beside the title takes a second header line rather than being cut short.
    /// Each row is one button (poke or ray) that asks for its article; a row without an id (no link) is not interactable.
    /// The row whose article is open carries the selected-row tint (as in 관심종목). Rows end above the resize handle's
    /// grab square.
    /// </summary>
    public sealed class NewsPanel : HoloPanel
    {
        private const float Pitch = 60f;
        private const float TagW = 84f; // "연합뉴스" at 16 mm plus chip margins
        private const float HeadlineSize = 18f;
        /// <summary>Gap under each row button: a 56 mm target on the 60 mm pitch.</summary>
        private const float RowGap = 4f;

        [SerializeField] private TextMeshProUGUI _title;
        [SerializeField] private TextMeshProUGUI _status;
        [SerializeField] private TextMeshProUGUI _empty;
        [SerializeField] private RectTransform _rowsRoot;
        private readonly List<Row> _rows = new List<Row>();
        private float _rowsTop;
        private int _shown;
        private string _selectedId;

        private sealed class Row
        {
            public NewsRowView View;
            public Button Button;
            public SpatialCardGraphic Card;
            public SpatialCardGraphic TagChip;
            public TextMeshProUGUI Tag;
            public TextMeshProUGUI Time;
            public TextMeshProUGUI Headline;
            public Image Separator;
        }

        private const float StatusLineH = 26f; // 16 mm line box

        /// <summary>A row with an article id was pressed (poke, ray or the editor mouse via <see cref="TryRowAt"/>).</summary>
        public event Action<NewsRowView> ArticleRequested;

        /// <summary>The id of the highlighted row (the open article), or null.</summary>
        public string SelectedId => _selectedId;

        /// <summary>How many rows fit a panel of this size (at least 1) when the status shares the title line; a
        /// two-line header shows one fewer when the rows would not fit.</summary>
        public static int RowsFor(PanelRect rect) => RowsBelow(HoloStyle.SizeFor(rect).y, BodyTop);

        // The last row button ends above the resize handle's grab square.
        private static int RowsBelow(float height, float top) =>
            Math.Max(1, Mathf.FloorToInt((height - top - HoloStyle.HandleClearMm + RowGap) / Pitch));

        /// <summary>Highlights the row of this article id (null clears); rows keep it across renders.</summary>
        public void SetSelected(string id)
        {
            _selectedId = id;
            for (var i = 0; i < _shown && i < _rows.Count; i++) Paint(_rows[i]);
        }

        /// <summary>The interactable row whose button contains <paramref name="world"/> (a point on or just behind the panel).</summary>
        public bool TryRowAt(Vector3 world, out NewsRowView row)
        {
            row = null;
            if (_shown == 0) return false;
            var r = Root.rect;
            var local = Root.InverseTransformPoint(world);
            float x = local.x - r.xMin, fromTop = r.yMax - local.y;
            if (x < Pad || x > r.width - Pad) return false;
            var offset = fromTop - _rowsTop;
            if (offset < 0f) return false;
            var i = Mathf.FloorToInt(offset / Pitch);
            if (i < 0 || i >= _shown || offset - i * Pitch > Pitch - RowGap) return false;
            row = _rows[i].View;
            if (row?.Id != null) return true;
            row = null;
            return false;
        }

        protected override void Build()
        {
            _title = Holo.Text(transform, "Title", Font, TitleSize, HoloStyle.Ink);
            _title.text = "뉴스";
            _status = Holo.Text(transform, "Status", Font, HoloStyle.MinText, HoloStyle.Muted, TextAlignmentOptions.MidlineRight);
            _empty = Holo.Text(transform, "Empty", Font, 26f, HoloStyle.Muted, TextAlignmentOptions.Center);
            _rowsRoot = Holo.Node(transform, "Rows");
        }

        /// <param name="status">The feed's honesty label, <see cref="NewsView.Status"/>.</param>
        public void Render(IReadOnlyList<NewsRowView> rows, string status, PanelRect rect)
        {
            EnsureBuilt();
            var size = Size(rect);
            float w = size.x, h = size.y, inner = w - 2 * Pad;
            var titleW = Holo.Width(_title, _title.text) + 4f;
            Holo.Place(_title, Pad, Top, titleW, HeaderH);
            _status.text = status ?? string.Empty;
            var headerRight = w - CloseReserveMm;
            var beside = headerRight - (Pad + titleW + 12f);
            var y = BodyTop;
            if (Holo.Width(_status, _status.text) + 4f <= beside)
            {
                _status.alignment = TextAlignmentOptions.MidlineRight;
                Holo.Place(_status, Pad + titleW + 12f, Top, beside, HeaderH);
                Rule(w, Top + HeaderH + 3f);
            }
            else
            {
                // Second header line, left of the close button.
                _status.alignment = TextAlignmentOptions.MidlineLeft;
                var lineY = Top + HeaderH - 2f;
                Holo.Place(_status, Pad, lineY, headerRight - Pad, StatusLineH);
                Rule(w, lineY + StatusLineH + 1f);
                y = Mathf.Max(BodyTop, lineY + StatusLineH + 8f);
            }

            var shown = Math.Min(rows?.Count ?? 0, RowsBelow(h, y));
            Holo.Show(_empty, shown == 0);
            if (shown == 0)
            {
                Holo.Place(_empty, Pad, y, inner, h - y - Top);
                _empty.text = ViewFormat.None;
            }
            Holo.Place(_rowsRoot, 0f, 0f, w, h);
            EnsureRows(shown);
            _rowsTop = y;
            _shown = shown;
            for (var i = 0; i < shown; i++) LayoutRow(_rows[i], rows[i], y + i * Pitch, inner, i < shown - 1);
            for (var k = shown; k < _rows.Count; k++) { _rows[k].View = null; Holo.Show(_rows[k].Button, false); }
        }

        private void Paint(Row row)
        {
            var selected = row.View?.Id != null && row.View.Id == _selectedId;
            Holo.Paint(row.Card,
                selected ? HoloStyle.Alpha(HoloStyle.Cyan, .14f) : Color.clear,
                selected ? HoloStyle.BrightCyan : Color.clear,
                selected ? HoloStyle.SelectedLineWidth : 1.5f);
        }

        private void LayoutRow(Row row, NewsRowView view, float y, float inner, bool separator)
        {
            row.View = view;
            Holo.Show(row.Button, true);
            row.Button.interactable = view.Id != null;
            Holo.Place(row.Button, Pad, y, inner, Pitch - RowGap);
            Paint(row);
            var accent = view.IsFiling ? HoloStyle.Amber : HoloStyle.Cyan;
            Holo.Paint(row.TagChip, HoloStyle.Alpha(accent, view.IsFiling ? .16f : .06f), HoloStyle.Alpha(accent, view.IsFiling ? .9f : .45f), 1.5f);
            Holo.Place(row.TagChip, 4f, 2f, TagW, 26f);
            row.Tag.text = view.Tag;
            row.Tag.color = view.IsFiling ? HoloStyle.Amber : HoloStyle.Cyan;
            Holo.Place(row.Time, 4f, 30f, TagW, Holo.LineHeight(HoloStyle.MinText) - 4f);
            row.Time.text = view.TimeText;
            var headlineH = 2 * Holo.LineHeight(HeadlineSize) - 4f;
            Holo.Place(row.Headline, TagW + 14f, 0f, inner - TagW - 18f, headlineH);
            row.Headline.text = view.Title;
            Holo.Show(row.Separator, separator);
            Holo.Place(row.Separator, 0f, Pitch - RowGap + 1f, inner, 1f);
        }

        private void EnsureRows(int count)
        {
            if (_rows.Count == 0)
                for (var k = _rowsRoot.childCount - 1; k >= 0; k--) Holo.Destroy(_rowsRoot.GetChild(k).gameObject);
            while (_rows.Count < count)
            {
                var button = Holo.Button(_rowsRoot, "News row");
                var root = button.transform;
                var chip = Holo.Card(root, "Tag Chip", Color.clear, HoloStyle.Cyan, 1.5f, 5f);
                var tag = Holo.Text(chip.transform, "Tag", Font, HoloStyle.MinText, HoloStyle.Cyan, TextAlignmentOptions.Midline);
                Holo.Stretch(tag);
                tag.margin = new Vector4(4f, 0f, 4f, 0f);
                var headline = Holo.Text(root, "Headline", Font, HeadlineSize, HoloStyle.Ink, TextAlignmentOptions.TopLeft);
                headline.textWrappingMode = TextWrappingModes.Normal;
                headline.maxVisibleLines = 2;
                headline.lineSpacing = -8f;
                var row = new Row
                {
                    Button = button,
                    Card = (SpatialCardGraphic)button.targetGraphic,
                    TagChip = chip,
                    Tag = tag,
                    Time = Holo.Text(root, "Time", Font, HoloStyle.MinText, HoloStyle.Muted, TextAlignmentOptions.TopLeft, true),
                    Headline = headline,
                    Separator = Holo.Bar(root, "Separator", HoloStyle.Alpha(HoloStyle.Cyan, .12f)),
                };
                Holo.OnClick(button, () => { if (row.View?.Id != null) ArticleRequested?.Invoke(row.View); });
                _rows.Add(row);
            }
        }
    }
}
