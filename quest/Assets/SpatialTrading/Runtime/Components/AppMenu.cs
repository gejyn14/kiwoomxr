using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpatialTrading.Components
{
    /// <summary>
    /// The app menu: a fixed card that opens above the dock's 메뉴 button. Title, the gateway and 키움 status lines (dot and
    /// text, from <see cref="MenuStatus"/>), then 정면으로 · 기본 배치로 and 앱 종료. It is not a <see cref="HoloPanel"/>: it
    /// cannot be grabbed, resized or thrown away. Its bottom-right corner sits just above the 메뉴 button and
    /// <see cref="NearerMm"/> nearer the viewer than the dock (hand plane), drawn at <see cref="Scale"/>, so it draws and is poked in front of the panels.
    /// The editor's mouse fallback reaches the buttons through <see cref="TryPress"/> (one collider each).
    /// </summary>
    public sealed class AppMenu : MonoBehaviour
    {
        /// <summary>Drawn at the hand plane's scale, like the dock it opens from.</summary>
        public const float Scale = Domain.SpreadLayout.HandScale;
        public const float WidthMm = 300f;
        public const float HeightMm = 240f;
        /// <summary>Gap between the 메뉴 button's top edge and the card's bottom edge.</summary>
        public const float LiftMm = 6f;
        /// <summary>How much nearer the viewer than the dock the card sits.</summary>
        public const float NearerMm = 30f;
        public const float ButtonHeightMm = 55f;
        private const float Pad = 14f;
        private const float Gap = 10f;
        private const float RowH = 29f;
        private const float DotMm = 12f;
        private const int SortingOrder = 20; // over a flying panel's boost

        [SerializeField] private RectTransform _canvas;
        [SerializeField] private CanvasGroup _group;
        [SerializeField] private TMP_Text _gateway;
        [SerializeField] private TMP_Text _kiwoom;
        [SerializeField] private SpatialCardGraphic _gatewayDot;
        [SerializeField] private SpatialCardGraphic _kiwoomDot;
        [SerializeField] private Button _recenter;
        [SerializeField] private Button _reset;
        [SerializeField] private Button _quit;
        [SerializeField] private BoxCollider[] _colliders = new BoxCollider[0];
        private bool _wired;

        public event Action RecenterRequested, ResetRequested, QuitRequested;

        /// <summary>The card's world-space canvas (pivot at its bottom-right corner).</summary>
        public RectTransform Canvas => _canvas;
        public bool IsOpen => _canvas != null && _canvas.gameObject.activeSelf;
        public string GatewayText => _gateway != null ? _gateway.text : null;
        public string KiwoomText => _kiwoom != null ? _kiwoom.text : null;
        public Button RecenterButton => _recenter;
        public Button ResetButton => _reset;
        public Button QuitButton => _quit;

        /// <summary>Builds the card (closed); the scene generator saves it and adds the poke and ray canvas bindings.</summary>
        public void Configure(TMP_FontAsset font, Camera eye = null)
        {
            if (_canvas == null) Build(font, eye);
            EnsureWired();
        }

        private void Awake() => EnsureWired();

        private void EnsureWired()
        {
            if (_wired || _recenter == null) return;
            _wired = true;
            Holo.OnClick(_recenter, () => RecenterRequested?.Invoke());
            Holo.OnClick(_reset, () => ResetRequested?.Invoke());
            Holo.OnClick(_quit, () => QuitRequested?.Invoke());
        }

        private void Build(TMP_FontAsset font, Camera eye)
        {
            var go = new GameObject("Menu surface", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(CanvasGroup));
            go.layer = gameObject.layer;
            _canvas = (RectTransform)go.transform;
            _canvas.SetParent(transform, false);
            _canvas.localScale = Vector3.one * .001f;
            _canvas.pivot = new Vector2(1f, 0f);
            _canvas.localPosition = Vector3.zero;
            _canvas.sizeDelta = new Vector2(WidthMm, HeightMm);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = eye;
            canvas.sortingOrder = SortingOrder;
            _group = go.GetComponent<CanvasGroup>();

            var background = Holo.Card(_canvas, "Background", HoloStyle.PanelFill, HoloStyle.Alpha(HoloStyle.Cyan, .55f), HoloStyle.LineWidth, 12f, true);
            Holo.Stretch(background);
            var title = Holo.Text(_canvas, "Title", font, 20f, HoloStyle.Ink);
            title.text = "Kiwoom XR";
            Holo.Place(title, Pad, 10f, WidthMm - 2 * Pad, 32f);

            _gatewayDot = Dot("Gateway dot", 44f);
            _gateway = Line("Gateway", font, 44f);
            _kiwoomDot = Dot("Kiwoom dot", 44f + RowH + 1f);
            _kiwoom = Line("Kiwoom", font, 44f + RowH + 1f);

            var half = (WidthMm - 2 * Pad - Gap) * .5f;
            const float row1 = 111f, row2 = row1 + ButtonHeightMm + 8f;
            _recenter = ActionButton("정면으로", font, Pad, row1, half);
            _reset = ActionButton("기본 배치로", font, Pad + half + Gap, row1, half);
            // Bottom-left, away from the 메뉴 button under the card's bottom-right corner.
            _quit = ActionButton("앱 종료", font, Pad, row2, half);

            // The card swallows mouse presses that miss a button, so they never reach a panel behind it.
            var cardHit = new GameObject("Background collider").AddComponent<BoxCollider>();
            cardHit.transform.SetParent(_canvas, false);
            cardHit.center = new Vector3(-WidthMm * .5f, HeightMm * .5f, 5f);
            cardHit.size = new Vector3(WidthMm, HeightMm, 2f);
            _colliders = new[] { Hit(_recenter), Hit(_reset), Hit(_quit), cardHit };

            Show(default(LinkSnapshot));
            _canvas.gameObject.SetActive(false);
        }

        private SpatialCardGraphic Dot(string name, float y)
        {
            var dot = Holo.Card(_canvas, name, HoloStyle.Muted, HoloStyle.Muted, 0f, DotMm * .5f);
            Holo.Place(dot, Pad, y + (RowH - DotMm) * .5f, DotMm, DotMm);
            return dot;
        }

        private TMP_Text Line(string name, TMP_FontAsset font, float y)
        {
            var text = Holo.Text(_canvas, name, font, 18f, HoloStyle.Ink);
            Holo.Place(text, Pad + DotMm + 8f, y, WidthMm - 2 * Pad - DotMm - 8f, RowH);
            return text;
        }

        private Button ActionButton(string label, TMP_FontAsset font, float x, float y, float width)
        {
            var button = Holo.Button(_canvas, "Menu " + label);
            Holo.Place(button, x, y, width, ButtonHeightMm);
            var text = Holo.Text(button.transform, "Label", font, 20f, HoloStyle.Ink, TextAlignmentOptions.Center);
            text.text = label;
            Holo.Stretch(text);
            return button;
        }

        /// <summary>A press collider over the button (canvas millimetres; the button pivots on its centre).</summary>
        private static BoxCollider Hit(Button button)
        {
            var rect = (RectTransform)button.transform;
            var c = new GameObject(button.name + " collider").AddComponent<BoxCollider>();
            c.transform.SetParent(rect, false);
            c.size = new Vector3(rect.sizeDelta.x, rect.sizeDelta.y, 10f);
            return c;
        }

        /// <summary>Opens the card (or refreshes an open one) with these link lines.</summary>
        public void Show(LinkSnapshot s)
        {
            if (_canvas == null) return;
            var (gatewayText, gatewayDot) = MenuStatus.Gateway(s);
            var (kiwoomText, kiwoomDot) = MenuStatus.Kiwoom(s);
            if (_gateway.text != gatewayText) _gateway.text = gatewayText;
            if (_kiwoom.text != kiwoomText) _kiwoom.text = kiwoomText;
            Paint(_gatewayDot, gatewayDot);
            Paint(_kiwoomDot, kiwoomDot);
            Holo.Show(_canvas, true);
        }

        public void Hide() => Holo.Show(_canvas, false);

        /// <summary>Opacity multiplier for the whole card (1 = normal).</summary>
        public void SetDim(float alpha)
        {
            if (_group != null) _group.alpha = alpha;
        }

        private static void Paint(SpatialCardGraphic dot, StatusDot state)
        {
            var c = state == StatusDot.Live ? HoloStyle.Live : state == StatusDot.Pending ? HoloStyle.Amber : HoloStyle.Muted;
            Holo.Paint(dot, c, c, 0f);
        }

        /// <summary>Seats the card's bottom-right corner on <paramref name="bottomRight"/>, facing along <paramref name="rotation"/>.</summary>
        public void Place(Vector3 bottomRight, Quaternion rotation)
        {
            transform.SetPositionAndRotation(bottomRight, rotation);
            transform.localScale = Vector3.one * Scale;
        }

        /// <summary>Mouse fallback: presses the button whose collider this is (its own click path, tick included); a press on
        /// the card between buttons is taken and does nothing. False for any other collider or a closed menu.</summary>
        public bool TryPress(Collider c)
        {
            if (c == null || !c.gameObject.activeInHierarchy) return false;
            if (_colliders == null || Array.IndexOf(_colliders, c) < 0) return false;
            var button = c.GetComponentInParent<Button>();
            if (button != null) button.onClick.Invoke();
            return true;
        }
    }
}
