using System;
using Oculus.Interaction;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpatialTrading.Components
{
    /// <summary>
    /// The app menu: a fixed card that opens above the dock's 메뉴 button. Title, the gateway and 키움 status lines (dot and
    /// text, from <see cref="MenuStatus"/>), then 정면으로 · 기본 배치로 and 앱 종료, and two hint lines about the Quest menu. It is
    /// not a <see cref="HoloPanel"/>: it cannot be resized or thrown away, but it can be grabbed and moved like a panel and
    /// reopens where it was left (<see cref="MoveEnded"/>). Until moved, its bottom-right corner sits just above the 메뉴 button and
    /// <see cref="NearerMm"/> nearer the viewer than the dock (hand plane), drawn at <see cref="Scale"/>, so it draws and is poked in front of the panels.
    /// The editor's mouse fallback reaches the buttons through <see cref="TryPress"/> (one collider each).
    /// </summary>
    public sealed class AppMenu : MonoBehaviour
    {
        /// <summary>Drawn at the hand plane's scale, like the dock it opens from.</summary>
        public const float Scale = Domain.SpreadLayout.HandScale;
        public const float WidthMm = 300f;
        public const float HeightMm = 288f;
        /// <summary>Beside 앱 종료: where the Quest home menu comes from once the app is gone.</summary>
        public const string QuitHintText = "종료 후 Meta 버튼으로 홈 메뉴";
        public const string SystemHintText = "홈 · 시스템 메뉴: Meta 버튼 (또는 오른손 손바닥 핀치)";
        /// <summary>Gap between the 메뉴 button's top edge and the card's bottom edge.</summary>
        public const float LiftMm = 6f;
        /// <summary>How much nearer the viewer than the dock the card sits.</summary>
        public const float NearerMm = 30f;
        public const float ButtonHeightMm = 55f;
        private const float Pad = 14f;
        private const float Gap = 10f;
        private const float RowH = 29f;
        private const float DotMm = 12f;
        /// <summary>At the default seat: over a flying panel's boost, so the card is never hidden by the dock it opens from.</summary>
        public const int SeatSortingOrder = 20;
        /// <summary>A dropped card sorts like a panel (their base order): UI writes no depth, so a higher order would draw it
        /// over a panel that is physically nearer while poke and ray hit that panel.</summary>
        public const int MovedSortingOrder = 0;
        /// <summary>Same as <see cref="Spread.SpreadPanel"/>'s body: thick, and seated 1 mm behind the canvas plane.</summary>
        public const float BodyDepthM = .02f;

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
        [SerializeField] private Grabbable _grabbable;
        [SerializeField] private BoxCollider _grabBody, _grabStrip;
        [SerializeField] private GameObject[] _grabParts = new GameObject[0];
        [SerializeField] private Graphic _grabMark;
        private bool _wired;
        private bool _moving;
        private int _hovers;
        private Vector3 _grabStart;

        public event Action RecenterRequested, ResetRequested, QuitRequested;
        /// <summary>The root's world position on release, only when it moved at least <see cref="Spread.SpreadPanel.StillReleaseMeters"/>.</summary>
        public event Action<Vector3> MoveEnded;
        /// <summary>A grab that ended without a move (still release, focus lost): the card should go back to where it belongs.</summary>
        public event Action MoveAbandoned;

        /// <summary>The card's world-space canvas (pivot at its bottom-right corner).</summary>
        public RectTransform Canvas => _canvas;
        public bool IsMoving => _moving;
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

        private void OnEnable()
        {
            if (_grabbable != null) _grabbable.WhenPointerEventRaised += OnGrabPointer;
        }

        private void OnDisable()
        {
            if (_grabbable != null) _grabbable.WhenPointerEventRaised -= OnGrabPointer;
            _moving = false;
        }

        /// <summary>The generator's grab parts: the body (hand grab) and top strip (ray) colliders and everything that must
        /// exist only while the card is open. <paramref name="grabbable"/> and <paramref name="mark"/> may be null.</summary>
        public void ConfigureGrab(Grabbable grabbable, BoxCollider body, BoxCollider strip, GameObject[] grabParts, Graphic mark)
        {
            if (_grabbable != null) _grabbable.WhenPointerEventRaised -= OnGrabPointer;
            _grabbable = grabbable; _grabBody = body; _grabStrip = strip; _grabParts = grabParts ?? new GameObject[0]; _grabMark = mark;
            SeatGrabColliders(transform.localScale.x);
            if (isActiveAndEnabled && _grabbable != null) _grabbable.WhenPointerEventRaised += OnGrabPointer;
            ShowGrabParts(IsOpen);
            SetGrabMarkLit();
        }

        /// <summary>Seats the grab colliders on the card (root-local metres; the root origin is the card's bottom-right corner).
        /// The body sits just behind the canvas plane like a panel's, so the canvas (buttons, mouse and poke and ray UI) is always
        /// the nearer hit and a hand grab never lands in front of a button. The top strip covers only the title area, with no
        /// buttons under it, so it may stay at the plane and in front. Its overhang follows the scale as a panel's does.</summary>
        private void SeatGrabColliders(float scale)
        {
            var w = WidthMm * .001f;
            var h = HeightMm * .001f;
            if (_grabBody != null)
            {
                _grabBody.size = new Vector3(w, h, BodyDepthM);
                _grabBody.center = new Vector3(-w * .5f, h * .5f, BodyDepthM * .5f + .001f);
            }
            if (_grabStrip != null)
            {
                var overhang = HoloStyle.GrabStripOverhangFor(scale) * .001f;
                var depth = HoloStyle.GrabStripDepthMm * .001f + overhang;
                _grabStrip.size = new Vector3(HoloStyle.GrabStripWidthMm(WidthMm) * .001f, depth, .012f);
                _grabStrip.center = new Vector3(-w * .5f, h + overhang - depth * .5f, -.006f);
            }
        }

        private void ShowGrabParts(bool on)
        {
            foreach (var part in _grabParts) if (part != null && part.activeSelf != on) part.SetActive(on);
        }

        private void OnGrabPointer(PointerEvent e)
        {
            switch (e.Type)
            {
                case PointerEventType.Hover: _hovers++; SetGrabMarkLit(); break;
                case PointerEventType.Unhover: _hovers = Mathf.Max(0, _hovers - 1); SetGrabMarkLit(); break;
                case PointerEventType.Select: BeginMove(); break;
                case PointerEventType.Unselect:
                case PointerEventType.Cancel: EndMove(); break;
            }
        }

        private void SetGrabMarkLit()
        {
            if (_grabMark == null) return;
            var c = _grabMark.color;
            c.a = _hovers > 0 || _moving ? HoloStyle.GrabMarkHoverAlpha : HoloStyle.GrabMarkAlpha;
            _grabMark.color = c;
        }

        /// <summary>Starts a move (a grab or the mouse); false when closed or already moving.</summary>
        public bool BeginMove()
        {
            if (_moving || !IsOpen) return false;
            _moving = true;
            _grabStart = transform.position;
            SetGrabMarkLit();
            return true;
        }

        /// <summary>Ends a move. Moved at least <see cref="Spread.SpreadPanel.StillReleaseMeters"/>: <see cref="MoveEnded"/> with the
        /// root position; otherwise <see cref="MoveAbandoned"/>. <paramref name="drop"/> false (focus lost) never drops.</summary>
        public void EndMove(bool drop = true)
        {
            if (!_moving) return;
            _moving = false;
            SetGrabMarkLit();
            var still = Spread.SpreadPanel.StillReleaseMeters;
            if (drop && (transform.position - _grabStart).sqrMagnitude >= still * still) MoveEnded?.Invoke(transform.position);
            else MoveAbandoned?.Invoke();
        }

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
            canvas.sortingOrder = SeatSortingOrder;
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
            const float row1 = 111f, row2 = row1 + ButtonHeightMm + 8f, hintY = row2 + ButtonHeightMm + 4f;
            _recenter = ActionButton("정면으로", font, Pad, row1, half);
            _reset = ActionButton("기본 배치로", font, Pad + half + Gap, row1, half);
            // Bottom-left, away from the 메뉴 button under the card's bottom-right corner.
            _quit = ActionButton("앱 종료", font, Pad, row2, half);
            Hint("Quit hint", font, QuitHintText, Pad + half + Gap, row2, half, ButtonHeightMm);
            // Two lines at the 16 mm minimum text need 46.4 mm (Noto Sans KR line box 1.448 em); the box is 47.
            Hint("System hint", font, SystemHintText, Pad, hintY, WidthMm - 2 * Pad, HeightMm - hintY - 8f);

            // A press that misses a button lands on the grab body behind the canvas (see IsCardBody), never on a panel behind the card.
            _colliders = new[] { Hit(_recenter), Hit(_reset), Hit(_quit) };

            Show(default(LinkSnapshot));
            _canvas.gameObject.SetActive(false);
        }

        private void Hint(string name, TMP_FontAsset font, string text, float x, float y, float width, float height)
        {
            var hint = Holo.Text(_canvas, name, font, 16f, HoloStyle.Muted, TextAlignmentOptions.TopLeft);
            hint.text = text;
            hint.textWrappingMode = TextWrappingModes.Normal;
            Holo.Place(hint, x, y, width, height);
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

        /// <summary>A press collider over the button (canvas millimetres; the button pivots on its centre). Thin, from the canvas
        /// plane 2 mm back: the nearer hit over the grab body behind it, and never in front of the canvas.</summary>
        private static BoxCollider Hit(Button button)
        {
            var rect = (RectTransform)button.transform;
            var c = new GameObject(button.name + " collider").AddComponent<BoxCollider>();
            c.transform.SetParent(rect, false);
            c.center = new Vector3(0f, 0f, 1f);
            c.size = new Vector3(rect.sizeDelta.x, rect.sizeDelta.y, 2f);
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
            ShowGrabParts(true);
        }

        public void Hide()
        {
            if (_moving) EndMove(false);
            Holo.Show(_canvas, false);
            ShowGrabParts(false);
        }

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

        /// <summary>Seats the card's bottom-right corner on <paramref name="bottomRight"/>, facing along <paramref name="rotation"/>, drawn at <paramref name="scale"/>.
        /// <paramref name="moved"/> (a dropped pose): sorts like a panel instead of over the dock.</summary>
        public void Place(Vector3 bottomRight, Quaternion rotation, float scale, bool moved = false)
        {
            transform.SetPositionAndRotation(bottomRight, rotation);
            transform.localScale = Vector3.one * scale;
            if (_canvas != null)
            {
                var canvas = _canvas.GetComponent<Canvas>();
                var order = moved ? MovedSortingOrder : SeatSortingOrder;
                if (canvas != null && canvas.sortingOrder != order) canvas.sortingOrder = order;
            }
            SeatGrabColliders(scale);
        }

        /// <summary>True for the grab volumes (body behind the card, title strip): a mouse press on one, between the buttons, moves the card.</summary>
        public bool IsCardBody(Collider c) =>
            c != null && (c == _grabBody || c == _grabStrip) && c.gameObject.activeInHierarchy;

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
