using System;
using System.Collections.Generic;
using System.Linq;
using SpatialTrading.Components;
using SpatialTrading.Domain;
using SpatialTrading.Market;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;
using InputDevices = UnityEngine.XR.InputDevices;
using DomainPlane = SpatialTrading.Domain.Plane;

namespace SpatialTrading.Spread
{
    /// <summary>
    /// The trader spread: owns the <see cref="SpreadLayout"/>, pins the workspace origin to the head position and yaw,
    /// routes the selected instrument (picked in 관심종목) into the chart, order book, news and the <see cref="OrderTicket"/>,
    /// and redraws the panels from <see cref="MarketDataSession"/>. Eye plane: 1.10 m ahead at head height, 50 mm cells.
    /// Hand plane: 0.45 m ahead, 0.24 m below, 35 mm cells at 0.7× scale. Grid panels face the workspace forward (yaw
    /// only). A released panel floats where it was let go (clamped to 0.40-3.0 m from the head) and turns to face the
    /// wearer; its pose is kept relative to the origin, so Recenter carries it along. The app menu card can be grabbed and
    /// moved the same way and reopens where it was left (<see cref="DropMenu"/>); Reset puts it back above the dock.
    /// Nothing here sends an order.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class SpreadWorkspace : MonoBehaviour
    {
        public const float EyeDistance = 1.10f;
        public const float HandDistance = 0.45f;
        public const float HandHeight = -0.24f;
        private const float MouseClickPixels = 6f;
        /// <summary>Opacity of the panels, dock and menu while the system menu has input focus.</summary>
        public const float UnfocusedAlpha = 0.35f;
        private static readonly TimeSpan Kst = TimeSpan.FromHours(9);

        [SerializeField] private Transform _head;
        [SerializeField] private Camera _eye;
        [SerializeField] private MarketDataSession _market;
        [SerializeField] private PalmTray _tray;
        [SerializeField] private SpreadDock _dock;
        [SerializeField] private AppMenu _menu;
        [SerializeField] private SpreadPanel[] _panels = new SpreadPanel[0];
        /// <summary>The rig's poke, ray and grab interactor objects: switched off while the app has no input focus.</summary>
        [SerializeField] private GameObject[] _interactors = new GameObject[0];

        private readonly SpreadLayout _layout = SpreadLayout.TraderDefault();
        private readonly OrderTicket _ticket = new OrderTicket();
        private readonly Dictionary<PanelId, SpreadPanel> _byId = new Dictionary<PanelId, SpreadPanel>();
        private readonly RenderMemo<PanelId> _rendered = new RenderMemo<PanelId>(); // last render inputs per panel
        private OrderPreview _preview; // cached once per 매수 준비; never re-prepared on render
        private InstrumentRef _selected = TraderCatalog.Samsung;
        private string _interval = ChartPanel.Daily;
        private TradingSession _session = TradingSession.Closed;
        private float _nextTick;
        private int _newsMinute = -1;
        private Vector3 _originPosition;
        private Quaternion _originRotation = Quaternion.identity;
        // Floating panels: workspace-relative centre and yaw relative to the origin yaw.
        private readonly Dictionary<PanelId, (Vector3 local, float yawDeg, float pitchDeg, bool spun)> _free =
            new Dictionary<PanelId, (Vector3 local, float yawDeg, float pitchDeg, bool spun)>();
        private bool _placed;
        private XRInputSubsystem _input;
        private int _readyAfterFrame;
        /// <summary>No XR: frames the camera must hold still before the workspace pins to it.</summary>
        private const int SettleFrames = 10;
        private int _stillFrames;
        private bool _started;
        private readonly LatestRequest _articleRequest = new LatestRequest();

        private enum MouseDrag { None, Move, Resize, Spin, Menu }
        private MouseDrag _drag;
        private SpreadPanel _dragPanel;
        private Transform _dragTarget;
        private UnityEngine.Plane _dragPlane;
        private Vector3 _dragOffset;
        private Vector2 _pressAt;
        private Vector3 _pressPoint;

        /// <summary>Where the menu card was dropped: workspace-relative position of its bottom-right corner, yaw and pitch from
        /// the workspace forward, and the drawn scale. Null: it opens above the dock's 메뉴 button.</summary>
        private (Vector3 local, float yawDeg, float pitchDeg, float scale)? _menuPose;

        private bool _hasFocus = true;
        /// <summary>Interactors this workspace switched off on focus loss (one already off stays off on return).</summary>
        private readonly List<GameObject> _switchedOff = new List<GameObject>();

        /// <summary>Raised after any placement, dismissal, restore or reset.</summary>
        public event Action LayoutChanged;

        public SpreadLayout Layout => _layout;
        /// <summary>The instrument the chart, order book, news and order ticket follow (one of <see cref="TraderCatalog.Charts"/>).</summary>
        public InstrumentRef SelectedInstrument => _selected;
        /// <summary>The chart's interval: "1D" or "4H".</summary>
        public string Interval => _interval;
        public OrderTicket Ticket => _ticket;
        public OrderPreview CachedPreview => _preview;
        public TradingSession Session => _session;
        public Quaternion Rotation => _originRotation;
        public Vector3 Origin => _originPosition;
        public Transform Head => _head;
        public Camera Eye => _eye;
        public MarketDataSession Market => _market;
        public IReadOnlyList<SpreadPanel> Panels => _panels;
        public SpreadPanel Panel(PanelId id) => _byId.TryGetValue(id, out var p) ? p : null;

        public void Configure(Transform head, Camera eye, MarketDataSession market, PalmTray tray, SpreadPanel[] panels,
            SpreadDock dock = null, AppMenu menu = null, GameObject[] interactors = null)
        {
            _head = head; _eye = eye; _market = market; _tray = tray; _panels = panels; _dock = dock; _menu = menu;
            _interactors = interactors ?? new GameObject[0];
        }

        /// <summary>Panel centre in workspace space (x right, y up, z forward; metres from the head), in the plane's cells.</summary>
        public static Vector3 LocalCenter(PanelRect r)
        {
            var cell = SpreadLayout.CellMetersFor(r.Plane);
            var x = (r.X + r.Width * .5f) * cell;
            var y = (r.Y + r.Height * .5f) * cell;
            return r.Plane == DomainPlane.Eye ? new Vector3(x, y, EyeDistance) : new Vector3(x, y + HandHeight, HandDistance);
        }

        public Vector3 WorldCenter(PanelRect r) => _originPosition + _originRotation * LocalCenter(r);

        /// <summary>True when the panel has left the grid (moved or turned by hand).</summary>
        public bool IsFloating(PanelId id) => _layout.IsFloating(id);

        /// <summary>True when the panel was turned by hand (spin handle): it keeps that yaw, flat, wherever it is moved.</summary>
        public bool IsSpun(PanelId id) => _layout.IsFloating(id) && _free.TryGetValue(id, out var f) && f.spun;

        /// <summary>World pose of a panel: a floating one keeps its stored workspace-relative spot, yaw and pitch, a grid one sits in
        /// its cell facing the workspace forward.</summary>
        public void PoseFor(PanelId id, out Vector3 position, out Quaternion rotation)
        {
            if (_layout.IsFloating(id) && _free.TryGetValue(id, out var f))
            {
                position = _originPosition + _originRotation * f.local;
                rotation = _originRotation * Quaternion.Euler(f.pitchDeg, f.yawDeg, 0f);
                return;
            }
            position = WorldCenter(_layout[id]);
            rotation = _originRotation;
        }

        private void PlaceAt(SpreadPanel panel, bool animate)
        {
            PoseFor(panel.Id, out var position, out var rotation);
            panel.Place(_layout[panel.Id], position, rotation, animate);
        }

        private static DateTimeOffset NowKst => DateTimeOffset.UtcNow.ToOffset(Kst);

        private void Awake()
        {
            foreach (var panel in _panels)
            {
                if (panel == null) continue;
                _byId[panel.Id] = panel;
                panel.Dismissed += (p, direction) => Dismiss(p.Id, direction);
                var id = panel.Id;
                // The close button (×) is the non-gesture alternative to the flick: same path, thrown to the panel's own right.
                var self = panel;
                if (panel.Content != null) panel.Content.CloseRequested += () => Dismiss(id, self.transform.rotation * Vector3.right);
                switch (panel.Content)
                {
                    case WatchlistPanel watchlist:
                        watchlist.Selected += SelectInstrument;
                        break;
                    case ChartPanel chart:
                        chart.IntervalChanged += SetInterval;
                        break;
                    case OrderPanel order:
                        order.TypeChosen += ChooseType;
                        order.PrepareRequested += Prepare;
                        break;
                    case NewsPanel news:
                        news.ArticleRequested += OpenArticle;
                        break;
                    case ArticlePanel article:
                        article.OpenOriginalRequested += OpenOriginal;
                        break;
                }
            }
            if (_market != null) _market.Changed += Render;
            if (_market != null) _market.Changed += RefreshMenu;
            if (_menu != null)
            {
                _menu.RecenterRequested += MenuRecenter;
                _menu.ResetRequested += MenuReset;
                _menu.QuitRequested += MenuQuit;
                _menu.MoveEnded += DropMenu;
                _menu.MoveAbandoned += PlaceMenu;
            }
            LayoutChanged += PlaceMenu;
        }

        private void OnDestroy()
        {
            if (_market != null) _market.Changed -= Render;
            if (_market != null) _market.Changed -= RefreshMenu;
            if (_menu != null)
            {
                _menu.RecenterRequested -= MenuRecenter;
                _menu.ResetRequested -= MenuReset;
                _menu.QuitRequested -= MenuQuit;
                _menu.MoveEnded -= DropMenu;
                _menu.MoveAbandoned -= PlaceMenu;
            }
            LayoutChanged -= PlaceMenu;
            if (_input != null) _input.trackingOriginUpdated -= OnTrackingOriginUpdated;
            _input = null;
        }

        private void Start()
        {
            Application.targetFrameRate = 72;
            _session = TradingSessions.SessionAt(NowKst);
            _ticket.Select(SelectedInstrument, _session);
            // Provisional placement from the current camera pose (Mac editor backup has no XR at all); once an XR
            // runtime reports a tracked head (headset or Meta XR Simulator), LateUpdate pins the workspace to it.
            PlaceAt(false);
            _started = true;
            if (_market != null) _market.SubscribeAll(Guid.NewGuid());
            Render();
        }

        // ---------- origin ----------

        /// <summary>Pins the workspace origin to the current head position and yaw, then lays every panel out again.</summary>
        public void Recenter()
        {
            if (_head == null) return;
            var forward = Vector3.ProjectOnPlane(_head.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.ProjectOnPlane(_head.up, Vector3.up) * -1f; // looking straight down/up
            if (forward.sqrMagnitude < 0.01f) return;
            _originPosition = _head.position;
            _originRotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
            _placed = true;
            PlaceAll(false);
        }

        /// <summary>True once the origin is pinned: a tracked XR head, an explicit <see cref="Recenter"/>, or (no XR) a camera
        /// that has held still for <see cref="SettleFrames"/> frames.</summary>
        public bool IsPlaced => _placed;

        private void PlaceAt(bool placed)
        {
            Recenter();
            _placed = placed;
        }

        private void LateUpdate()
        {
            if (_placed) return;
            if (!XRSettings.isDeviceActive)
            {
                // No XR runtime: follow the camera while the rig settles, then pin once it has held still for
                // SettleFrames frames (or as soon as a mouse drag starts), so later snaps and flights are never re-laid out.
                if (_head == null) return;
                if (_drag != MouseDrag.None) { _placed = true; return; }
                var forward = Vector3.ProjectOnPlane(_head.forward, Vector3.up);
                var turned = forward.sqrMagnitude > 0.01f && Vector3.Angle(forward, _originRotation * Vector3.forward) > .1f;
                if ((_head.position - _originPosition).sqrMagnitude > 1e-6f || turned)
                {
                    PlaceAt(false);
                    _stillFrames = 0;
                }
                else if (++_stillFrames >= SettleFrames) _placed = true;
                return;
            }
            var input = OVRManager.GetCurrentInputSubsystem();
            if (input != _input)
            {
                if (_input != null) _input.trackingOriginUpdated -= OnTrackingOriginUpdated;
                _input = input;
                if (_input != null) _input.trackingOriginUpdated += OnTrackingOriginUpdated;
                OnTrackingOriginUpdated(_input);
            }
            // Wait for floor origin and a tracked head pose already applied to the rig (same rule as the old shell).
            if (_head == null || _input == null || !_input.running || Time.frameCount < _readyAfterFrame ||
                _input.GetTrackingOriginMode() != TrackingOriginModeFlags.Floor) return;
            var device = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (!device.isValid || !device.TryGetFeatureValue(CommonUsages.isTracked, out var tracked) || !tracked ||
                !device.TryGetFeatureValue(CommonUsages.devicePosition, out var position) ||
                Vector3.Distance(_head.localPosition, position) > 0.001f) return;
            Recenter();
        }

        private void OnTrackingOriginUpdated(XRInputSubsystem input)
        { _placed = false; _readyAfterFrame = Time.frameCount + 2; }

        private void PlaceAll(bool animate)
        {
            if (_dock != null) _dock.Place();
            PlaceMenu();
            foreach (var panel in _panels)
            {
                // Dismissed or mid-flight panels keep their own motion; Restore and Reset place them again.
                if (panel == null || _layout.IsDismissed(panel.Id) || panel.IsFlying) continue;
                PlaceAt(panel, animate);
            }
        }

        // ---------- app menu ----------

        public bool MenuOpen => _menu != null && _menu.IsOpen;

        /// <summary>Dock 메뉴, M key or controller ≡. Ignored while the system menu has input focus.</summary>
        public void ToggleMenu()
        {
            if (!_hasFocus) return;
            if (MenuOpen) CloseMenu();
            else OpenMenu();
        }

        /// <summary>Opens the app menu above the dock's 메뉴 button with the current link lines.</summary>
        public void OpenMenu()
        {
            if (_menu == null) return;
            _menu.Show(Link());
            PlaceMenu();
        }

        public void CloseMenu()
        {
            if (_menu != null) _menu.Hide();
        }

        private void MenuRecenter() { CloseMenu(); Recenter(); }
        private void MenuReset() { CloseMenu(); Reset(); }
        private static void MenuQuit() => AppQuit.Quit();

        private LinkSnapshot Link() =>
            _market != null ? _market.Link : new LinkSnapshot(false, false, null, null, false, null);

        private void RefreshMenu()
        {
            if (MenuOpen) _menu.Show(Link());
        }

        /// <summary>True while a dropped pose is stored: the menu reopens there, not above the 메뉴 button.</summary>
        public bool MenuMoved => _menuPose.HasValue;

        /// <summary>The menu card was let go with its bottom-right corner at <paramref name="world"/>. The panel drop rules apply
        /// to the card's centre (so the facing and tilt are those of the card's middle and a scale change grows it about the
        /// centre): clamped to 0.40-3.0 m from the head, facing the wearer and tilted toward the eyes, scale by plane. The corner
        /// is backed out of that centre and stored relative to the origin.</summary>
        public void DropMenu(Vector3 world)
        {
            var head = _head != null ? _head.position : _originPosition;
            var fallbackYaw = _originRotation.eulerAngles.y;
            var held = _menu.transform;
            var w = AppMenu.WidthMm * .001f;
            var h = AppMenu.HeightMm * .001f;
            var centre = world + held.rotation * new Vector3(-w * .5f, h * .5f, 0f) * held.lossyScale.x;
            var (x, z) = FreePlacement.ClampDistance(head.x, head.z, centre.x, centre.z, fallbackYaw);
            var plane = FreePlacement.PlaneFor(head.x, head.z, x, z);
            var scale = SpreadLayout.ScaleFor(plane);
            var yaw = FreePlacement.FacingYawDeg(head.x, head.z, x, z, fallbackYaw);
            var horizontal = Mathf.Sqrt((x - head.x) * (x - head.x) + (z - head.z) * (z - head.z));
            var pitch = FreePlacement.TiltDeg(head.y, centre.y, horizontal);
            var yawDelta = Mathf.DeltaAngle(fallbackYaw, yaw);
            var rotation = _originRotation * Quaternion.Euler(pitch, yawDelta, 0f);
            var corner = new Vector3(x, centre.y, z) - rotation * new Vector3(-w * .5f, h * .5f, 0f) * scale;
            var local = Quaternion.Inverse(_originRotation) * (corner - _originPosition);
            _menuPose = (local, yawDelta, pitch, scale);
            PlaceMenu();
        }

        /// <summary>Seats the menu where it was dropped, or else its bottom-right corner just above the 메뉴 button,
        /// <see cref="AppMenu.NearerMm"/> nearer than the dock, facing the workspace forward.</summary>
        private void PlaceMenu()
        {
            if (!MenuOpen || _menu.IsMoving) return; // a closed menu is placed when it opens; a held one follows the hand
            if (_menuPose.HasValue)
            {
                var f = _menuPose.Value;
                _menu.Place(_originPosition + _originRotation * f.local, _originRotation * Quaternion.Euler(f.pitchDeg, f.yawDeg, 0f), f.scale, true);
                return;
            }
            Vector3 topRight;
            var gear = _dock != null ? _dock.MenuButtonRect : null;
            if (gear != null)
            {
                _dock.Refresh(); // lay the dock out first: it may not have seen this layout change yet
                var corners = new Vector3[4];
                gear.GetWorldCorners(corners);
                topRight = corners[2];
            }
            else
            {
                // No dock: where its 메뉴 button sits with nothing dismissed.
                var local = SpreadDock.LocalTopRight + new Vector3(-SpreadDock.PadMm * SpreadDock.Scale * .001f,
                    -(SpreadDock.HeightMm - SpreadDock.ButtonHeightMm) * .5f * SpreadDock.Scale * .001f, 0f);
                topRight = _originPosition + _originRotation * local;
            }
            _menu.Place(topRight + _originRotation * new Vector3(0f, AppMenu.LiftMm * .001f, -AppMenu.NearerMm * .001f), _originRotation, AppMenu.Scale);
        }

        // ---------- input focus (system menu) ----------

        /// <summary>False while the Quest system menu (Meta button, right palm pinch) holds input focus.</summary>
        public bool HasInputFocus => _hasFocus;

        /// <summary>
        /// Focus lost: every panel, the dock and the menu dim to <see cref="UnfocusedAlpha"/>, the rig's interactors switch
        /// off, a grab in progress ends as a release would (no flick), and the keyboard, mouse and ≡ toggles are ignored.
        /// Focus back: full brightness and the interactors that were on. Layout and menu open/closed are left as they are.
        /// </summary>
        public void SetInputFocus(bool hasFocus)
        {
            if (hasFocus == _hasFocus) return;
            _hasFocus = hasFocus;
            var alpha = hasFocus ? 1f : UnfocusedAlpha;
            if (hasFocus)
            {
                foreach (var go in _switchedOff) if (go != null) go.SetActive(true);
                _switchedOff.Clear();
            }
            else
            {
                // Settled first, so the SDK's own Unselect when the interactors go off finds nothing held and cannot flick.
                EndHolds();
                foreach (var go in _interactors)
                {
                    if (go == null || !go.activeSelf) continue;
                    go.SetActive(false);
                    _switchedOff.Add(go);
                }
            }
            foreach (var panel in _panels) if (panel != null) panel.SetDim(alpha);
            if (_dock != null) _dock.SetDim(alpha);
            if (_tray != null && _tray.Dock != null) _tray.Dock.SetDim(alpha);
            if (_menu != null) _menu.SetDim(alpha);
        }

        /// <summary>Settles anything mid-grab: panels (move, resize, spin) and the editor's mouse drag.</summary>
        private void EndHolds()
        {
            foreach (var panel in _panels) if (panel != null && panel.IsHeld) panel.EndHold();
            _drag = MouseDrag.None; _dragPanel = null; _dragTarget = null;
            if (_menu != null && _menu.IsMoving) _menu.EndMove(false); // left where the pose says, no drop
        }

        // ---------- selection and order ticket ----------

        /// <summary>Selects a watchlist instrument: the chart, the order book, the order ticket and the news ranking follow
        /// it. An instrument outside <see cref="TraderCatalog.Charts"/> is ignored. 코스피 locks the ticket as an index.</summary>
        public void SelectInstrument(InstrumentRef instrument)
        {
            if (instrument == null || !TraderCatalog.Charts.Contains(instrument)) return;
            if (!instrument.Equals(_selected))
            {
                _selected = instrument;
                _ticket.Select(_selected, _session);
                _preview = null;
            }
            Render();
        }

        public void SetInterval(string interval)
        {
            if (interval != ChartPanel.Daily && interval != ChartPanel.FourHour) return;
            _interval = interval;
            RenderPanel(PanelId.Chart);
        }

        private void ChooseType(OrderType type)
        {
            if (_layout.IsDismissed(PanelId.Order)) return; // a press during the dismiss flight must not revive a cancelled ticket
            var before = _ticket.Type;
            if (_ticket.TryChooseType(type) && type != before) _preview = null;
            RenderPanel(PanelId.Order);
        }

        /// <summary>매수 준비: prepares once and caches the preview. "확인" on the card sends nothing anywhere.</summary>
        private void Prepare()
        {
            if (_layout.IsDismissed(PanelId.Order)) return; // see ChooseType
            var code = SelectedInstrument.Code;
            var ask = _market?.Book(code)?.Value?.Asks.FirstOrDefault(l => l.Rank == 1);
            decimal? bestAsk = ask != null && ask.Price > 0m ? ask.Price : (decimal?)null;
            var last = _market?.Quote(code)?.Value?.LastPrice;
            _preview = _ticket.TryPrepare(bestAsk, last, out var preview) ? preview : null;
            RenderPanel(PanelId.Order);
        }

        private void Update()
        {
            if (Time.unscaledTime >= _nextTick)
            {
                _nextTick = Time.unscaledTime + 1f;
                Tick();
            }
            if (!_hasFocus) return; // system menu up: no keyboard, ≡ or mouse
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.rKey.wasPressedThisFrame) Reset();
                if (keyboard.mKey.wasPressedThisFrame) ToggleMenu();
                if (keyboard.tKey.wasPressedThisFrame && _tray != null) _tray.Toggle();
                if (keyboard.digit1Key.wasPressedThisFrame) SelectInstrument(TraderCatalog.Charts[0]);
                if (keyboard.digit2Key.wasPressedThisFrame) SelectInstrument(TraderCatalog.Charts[1]);
                if (keyboard.digit3Key.wasPressedThisFrame) SelectInstrument(TraderCatalog.Charts[2]);
                if (keyboard.digit4Key.wasPressedThisFrame) SelectInstrument(TraderCatalog.Charts[3]);
            }
            if (OVRInput.GetDown(OVRInput.Button.Start)) ToggleMenu(); // left controller ≡, or a left-hand palm pinch
            if (!XRSettings.isDeviceActive) UpdateMouse();
        }

        /// <summary>1 s session clock (KST). A session change re-selects the same instrument: the ticket has no SetSession.</summary>
        private void Tick()
        {
            RefreshMenu(); // the heartbeat age grows without a Changed
            var now = NowKst;
            var session = TradingSessions.SessionAt(now);
            if (session != _session)
            {
                _session = session;
                _ticket.Select(SelectedInstrument, _session); // resets the chosen type; accepted
                _preview = null;
                RenderPanel(PanelId.Order);
            }
            var minute = now.Hour * 60 + now.Minute;
            if (minute != _newsMinute)
            {
                _newsMinute = minute; // news time text is relative to "today" (KST)
                RenderPanel(PanelId.News);
            }
        }

        // ---------- layout operations ----------

        /// <summary>Drops a released panel where it is let go: it floats there, clamped to 0.40-3.0 m from the head, facing the
        /// wearer and tilted toward the eyes (a panel the wearer turned by hand keeps its yaw, flat). The plane (and so the scale)
        /// follows the distance; the grid is not involved.</summary>
        public PanelRect Drop(PanelId id, Vector3 world)
        {
            var head = _head != null ? _head.position : _originPosition;
            var fallbackYaw = _originRotation.eulerAngles.y;
            var (x, z) = FreePlacement.ClampDistance(head.x, head.z, world.x, world.z, fallbackYaw);
            var plane = FreePlacement.PlaneFor(head.x, head.z, x, z);
            var rect = _layout.Float(id, plane);
            var local = Quaternion.Inverse(_originRotation) * (new Vector3(x, world.y, z) - _originPosition);
            if (_free.TryGetValue(id, out var old) && old.spun)
                _free[id] = (local, old.yawDeg, 0f, true);
            else
            {
                var yaw = FreePlacement.FacingYawDeg(head.x, head.z, x, z, fallbackYaw);
                var horizontal = Mathf.Sqrt((x - head.x) * (x - head.x) + (z - head.z) * (z - head.z));
                var pitch = FreePlacement.TiltDeg(head.y, world.y, horizontal);
                _free[id] = (local, Mathf.DeltaAngle(fallbackYaw, yaw), pitch, false);
            }
            Apply(id, true);
            return rect;
        }

        /// <summary>The spin handle was released: the panel stays where it is, floating, turned to this world yaw, flat, and
        /// remembers that it was turned by hand.</summary>
        public void SetSpin(PanelId id, float worldYawDeg)
        {
            var panel = Panel(id);
            if (panel == null || _layout.IsDismissed(id)) return;
            _layout.Float(id, _layout[id].Plane);
            var local = Quaternion.Inverse(_originRotation) * (panel.transform.position - _originPosition);
            _free[id] = (local, Mathf.DeltaAngle(_originRotation.eulerAngles.y, worldYawDeg), 0f, true);
            Apply(id, true);
        }

        /// <summary>Whole-cell resize from the bottom-right handle; keeps the top-left corner (a grid panel when that spot is free; a floating panel always).</summary>
        public PanelRect Resize(PanelId id, int width, int height)
        {
            var before = _layout[id];
            var top = before.Y + before.Height;
            var r = _layout.Resize(id, width, height);
            var cell = SpreadLayout.CellMetersFor(r.Plane);
            if (_layout.IsFloating(id) && _free.TryGetValue(id, out var f))
            {
                // Pin the top-left corner in the panel's own plane: the centre moves by half the size change.
                var yawRot = Quaternion.Euler(f.pitchDeg, f.yawDeg, 0f);
                f.local += yawRot * new Vector3((r.Width - before.Width) * cell * .5f, -(r.Height - before.Height) * cell * .5f, 0f);
                _free[id] = f;
            }
            else if (r.Width != before.Width || r.Height != before.Height)
                r = _layout.Drop(id, r.Plane, (before.X + r.Width * .5f) * cell, (top - r.Height * .5f) * cell);
            Apply(id, true);
            return r;
        }

        /// <summary>Throws a panel away (flick or its close button). The order panel cancels any preflight first: no hidden
        /// order state. A panel already dismissed (mid-flight or gone) is left alone.</summary>
        public void Dismiss(PanelId id, Vector3 direction)
        {
            if (_layout.IsDismissed(id)) return;
            _layout.Dismiss(id);
            if (id == PanelId.Order)
            {
                _ticket.Cancel();
                _preview = null;
            }
            if (id == PanelId.Article) CloseArticle();
            var panel = Panel(id);
            if (panel != null) panel.FlyAway(direction);
            LayoutChanged?.Invoke();
        }

        /// <summary>Throws a panel away toward its own side of the spread (API and editor use).</summary>
        public void Dismiss(PanelId id)
        {
            var x = _layout.IsFloating(id) && _free.TryGetValue(id, out var f) ? f.local.x : LocalCenter(_layout[id]).x;
            Dismiss(id, _originRotation * (x >= 0f ? Vector3.right : Vector3.left));
        }

        public PanelRect Restore(PanelId id)
        {
            var wasDismissed = _layout.IsDismissed(id);
            var rect = _layout.Restore(id);
            if (wasDismissed) _free.Remove(id); // Restore only resets a dismissed panel
            var panel = Panel(id);
            if (panel != null && wasDismissed)
            {
                PlaceAt(panel, false);
                panel.Appear();
            }
            RenderPanel(id);
            LayoutChanged?.Invoke();
            return rect;
        }

        /// <summary>트레이더 기본: every panel back, default sizes and places; the article panel closes (it is not part of the
        /// default spread). Only once started: Unity also calls Reset in edit mode, where Start never runs.</summary>
        public void Reset()
        {
            if (!_started) return;
            var dismissed = new HashSet<PanelId>(_layout.Dismissed);
            _layout.Reset();
            _free.Clear();
            _menuPose = null;
            CloseArticle();
            foreach (var panel in _panels)
            {
                if (panel == null) continue;
                if (_layout.IsDismissed(panel.Id))
                {
                    // Default-dismissed (the article): gone at once, no flight.
                    panel.Settle();
                    panel.gameObject.SetActive(false);
                    continue;
                }
                if (dismissed.Contains(panel.Id) || !panel.gameObject.activeSelf)
                {
                    PlaceAt(panel, false);
                    panel.Appear();
                }
                else
                {
                    panel.Settle();
                    PlaceAt(panel, true);
                }
            }
            _rendered.Clear(); // every panel draws afresh after a reset
            Render();
            LayoutChanged?.Invoke();
        }

        /// <summary>Puts a panel back on its current pose (grid cell or free pose) after a release that did not move it.</summary>
        public void Return(PanelId id) => Apply(id, true);

        private void Apply(PanelId id, bool animate)
        {
            var panel = Panel(id);
            if (panel != null && !_layout.IsDismissed(id))
                PlaceAt(panel, animate);
            RenderPanel(id);
            LayoutChanged?.Invoke();
        }

        // ---------- article ----------

        /// <summary>A headline was tapped: opens the article panel (first beside 뉴스, on its plane and at its yaw; an open
        /// one keeps its place), shows "loading", highlights the row and fetches the article. Only the latest request's reply
        /// is shown; with no gateway settings the panel says the body is unavailable at once.</summary>
        public void OpenArticle(NewsRowView row)
        {
            if (row?.Id == null) return;
            var panel = Panel(PanelId.Article);
            if (panel == null || !(panel.Content is ArticlePanel article)) return;
            if (_layout.IsDismissed(PanelId.Article))
            {
                PlaceArticleBesideNews();
                PlaceAt(panel, false);
                panel.Appear();
                LayoutChanged?.Invoke();
            }
            var rect = _layout[PanelId.Article];
            article.ShowLoading(row, rect);
            if (Panel(PanelId.News)?.Content is NewsPanel news) news.SetSelected(row.Id);
            // A reply for an earlier ticket is dropped (the request itself runs to its end so it is disposed).
            var ticket = _articleRequest.Next();
            Uri uri = null;
            if (MarketDataSession.TryGatewaySettings(out var stream, out var token))
            {
                try { uri = GatewayStreamContract.ArticleUri(stream, row.Id); }
                catch (ArgumentException) { } // not a well-formed id or stream address: unavailable
            }
            if (uri == null)
            {
                article.ShowUnavailable(row, _layout[PanelId.Article]);
                return;
            }
            StartCoroutine(ArticleClient.Fetch(uri, token,
                doc =>
                {
                    if (!_articleRequest.IsCurrent(ticket)) return;
                    if (doc.Id != row.Id) { article.ShowUnavailable(row, _layout[PanelId.Article]); return; } // not the tapped item
                    article.Show(doc, _layout[PanelId.Article]);
                },
                () =>
                {
                    if (!_articleRequest.IsCurrent(ticket)) return;
                    article.ShowUnavailable(row, _layout[PanelId.Article]);
                }));
        }

        /// <summary>Un-dismisses the article as a floating panel just right of 뉴스: same plane (so the same scale), same yaw and
        /// pitch, centres apart by half of each width. Never placed by the grid (its default cell lies outside it).</summary>
        private void PlaceArticleBesideNews()
        {
            PoseFor(PanelId.News, out var newsAt, out var newsRot);
            var newsRect = _layout[PanelId.News];
            float yaw = 0f, pitch = 0f;
            if (_layout.IsFloating(PanelId.News) && _free.TryGetValue(PanelId.News, out var f)) { yaw = f.yawDeg; pitch = f.pitchDeg; }
            _layout.Restore(PanelId.Article);
            var rect = _layout.Float(PanelId.Article, newsRect.Plane);
            var half = (HoloStyle.SizeFor(newsRect).x + HoloStyle.SizeFor(rect).x) * .5f * .001f * SpreadLayout.ScaleFor(newsRect.Plane);
            var world = newsAt + newsRot * Vector3.right * half;
            _free[PanelId.Article] = (Quaternion.Inverse(_originRotation) * (world - _originPosition), yaw, pitch, false);
        }

        /// <summary>The article closed (thrown, ×, or reset): drop any reply in flight and clear the headline highlight.</summary>
        private void CloseArticle()
        {
            _articleRequest.Next();
            if (Panel(PanelId.News)?.Content is NewsPanel news) news.SetSelected(null);
        }

        private static void OpenOriginal(string url)
        {
            if (GatewayStreamContract.AllowedArticleUrl(url)) Application.OpenURL(url);
        }

        // ---------- data ----------

        public void SetPreview(bool preview)
        {
            if (_market == null) return;
            _market.Configure(preview);
            _market.SubscribeAll(Guid.NewGuid());
            Render();
        }

        /// <summary>
        /// Redraws the panels whose inputs moved since their last render: the observations they read (immutable, so
        /// compared by value reference and status), their rect, the selection, the session, the interval and the ticket.
        /// The stream raises <see cref="MarketDataSession.Changed"/> at tick rate; an unrelated tick redraws nothing.
        /// </summary>
        public void Render()
        {
            foreach (var panel in _panels)
                if (panel != null) RenderPanel(panel.Id, false);
        }

        /// <summary>Redraws one panel now, whatever it showed before (layout operations and explicit user actions).</summary>
        private void RenderPanel(PanelId id) => RenderPanel(id, true);

        private void RenderPanel(PanelId id, bool force)
        {
            var panel = Panel(id);
            if (panel == null || _market == null || _layout.IsDismissed(id) || !panel.gameObject.activeSelf)
            {
                _rendered.Forget(id); // a panel that comes back always draws afresh
                return;
            }
            var rect = _layout[id];
            // True when this panel already shows exactly these inputs; otherwise records them for the render that follows.
            bool Same(params object[] inputs)
            {
                if (!force && _rendered.Unchanged(id, inputs)) return true;
                _rendered.Remember(id, inputs);
                return false;
            }
            // A renderer failure never blocks the other panels.
            try
            {
                switch (panel.Content)
                {
                    case WatchlistPanel watchlist:
                    {
                        var instruments = TraderCatalog.Charts;
                        var inputs = new List<object> { _selected.Code, rect };
                        foreach (var i in instruments)
                        {
                            inputs.Add(RenderMemo.Of(_market.Daily(i.Code)));
                            inputs.Add(RenderMemo.Of(_market.Quote(i.Code)));
                            inputs.Add(_market.MarketLabel(i.Code, ChartPanel.Daily));
                            inputs.Add(_market.MarketLabel(i.Code));
                        }
                        if (Same(inputs.ToArray())) break;
                        var rows = WatchlistView.From(instruments, _market.Daily, _market.Quote,
                            code => _market.MarketLabel(code, ChartPanel.Daily), code => _market.MarketLabel(code), _selected);
                        watchlist.Render(rows, rect);
                        break;
                    }
                    case ChartPanel chart:
                    {
                        var instrument = _selected;
                        var interval = _interval;
                        var series = interval == ChartPanel.FourHour ? _market.FourHour(instrument.Code) : _market.Daily(instrument.Code);
                        var quote = _market.Quote(instrument.Code);
                        // The quote leads the header only when it comes from the series' own market (NXT hours: 1D stays KRX).
                        var seriesMarket = _market.MarketLabel(instrument.Code, interval);
                        var quoteMarket = _market.MarketLabel(instrument.Code);
                        if (Same(RenderMemo.Of(series), RenderMemo.Of(quote), instrument.Code, interval, seriesMarket, quoteMarket, rect)) break;
                        var view = ChartHeaderView.From(instrument, series, quote, interval, seriesMarket, quoteMarket);
                        chart.Render(view, series?.Value, interval, rect);
                        break;
                    }
                    case OrderBookPanel book:
                    {
                        var instrument = SelectedInstrument;
                        var snapshot = _market.Book(instrument.Code);
                        var quote = _market.Quote(instrument.Code);
                        var market = _market.MarketLabel(instrument.Code);
                        if (Same(RenderMemo.Of(snapshot), RenderMemo.Of(quote), instrument.Code, market, rect)) break;
                        book.Render(OrderBookView.From(snapshot, quote, SpreadLayout.BookDepthFor(rect), instrument, market), rect);
                        break;
                    }
                    case NewsPanel news:
                    {
                        var feed = _market.News();
                        var code = SelectedInstrument.Code;
                        if (Same(RenderMemo.Of(feed), code, _newsMinute, rect)) break;
                        news.Render(NewsView.Rank(feed, code, NowKst, NewsPanel.RowsFor(rect)), NewsView.Status(feed), rect);
                        break;
                    }
                    case ArticlePanel article:
                    {
                        // The panel holds its own state (loading, article, unavailable) and page; a resize re-lays it out.
                        if (Same(article.Version, article.Page, rect)) break;
                        article.Relayout(rect);
                        break;
                    }
                    case BalancePanel balance:
                    {
                        var account = _market.Balance();
                        if (Same(RenderMemo.Of(account), rect)) break;
                        balance.Render(BalanceView.From(account), rect);
                        break;
                    }
                    case OrderPanel order:
                    {
                        if (_ticket.State != TicketState.Preflight) _preview = null;
                        var code = SelectedInstrument.Code;
                        var snapshot = _market.Book(code);
                        var quote = _market.Quote(code);
                        if (Same(RenderMemo.Of(snapshot), RenderMemo.Of(quote), code, _session, rect, _ticket.State, _ticket.Type,
                                _ticket.LockReason, _ticket.HasSelection, _preview)) break;
                        order.Render(OrderView.From(_ticket, snapshot, _session, quote), rect, _preview);
                        break;
                    }
                }
            }
            catch (Exception error)
            {
                _rendered.Forget(id); // retried on the next change
                Debug.LogException(error, panel);
            }
        }

        // ---------- editor / Mac backup: mouse ----------

        private void UpdateMouse()
        {
            var mouse = Mouse.current;
            if (mouse == null || _eye == null || !_eye.isActiveAndEnabled) return;
            var at = mouse.position.ReadValue();
            var ray = _eye.ScreenPointToRay(at);
            if (mouse.leftButton.wasPressedThisFrame && _drag == MouseDrag.None)
            {
                if (!Physics.Raycast(ray, out var hit, 6f)) return;
                if (_dock != null && _dock.TryPress(hit.collider)) return;
                if (_tray != null && _tray.Dock != null && _tray.Dock.TryPress(hit.collider)) return;
                if (_menu != null && _menu.IsCardBody(hit.collider))
                {
                    if (!_menu.BeginMove()) return;
                    _drag = MouseDrag.Menu; _dragTarget = _menu.transform;
                    _dragPlane = new UnityEngine.Plane(_dragTarget.forward, _dragTarget.position);
                    _dragOffset = _dragPlane.Raycast(ray, out var md) ? _dragTarget.position - ray.GetPoint(md) : Vector3.zero;
                    return;
                }
                if (_menu != null && _menu.TryPress(hit.collider)) return;
                _pressAt = at;
                _pressPoint = hit.point;
                var panel = hit.collider.GetComponentInParent<SpreadPanel>();
                if (panel != null && !panel.IsFlying && !panel.IsHandle(hit.collider) && !panel.IsSpinHandle(hit.collider) && panel.Content != null && panel.Content.IsCloseAt(hit.point))
                {
                    panel.Content.CloseButton.onClick.Invoke(); // the button's own path: tick, then dismiss
                    return;
                }
                if (panel != null && panel.IsSpinHandle(hit.collider))
                {
                    if (!panel.BeginSpin()) return;
                    _drag = MouseDrag.Spin; _dragPanel = panel; _dragTarget = panel.SpinHandle;
                }
                else if (panel != null && panel.IsHandle(hit.collider))
                {
                    if (!panel.BeginResize()) return; // mid-flight: nothing to drag
                    _drag = MouseDrag.Resize; _dragPanel = panel; _dragTarget = panel.Handle;
                }
                else if (panel != null)
                {
                    if (!panel.BeginMove()) return;
                    _drag = MouseDrag.Move; _dragPanel = panel; _dragTarget = panel.transform;
                }
                else return;
                _dragPlane = new UnityEngine.Plane(_dragTarget.forward, _dragTarget.position);
                _dragOffset = _dragPlane.Raycast(ray, out var d) ? _dragTarget.position - ray.GetPoint(d) : Vector3.zero;
                return;
            }
            if (_drag == MouseDrag.None) return;
            if (mouse.leftButton.isPressed)
            {
                if (_dragPlane.Raycast(ray, out var d)) _dragTarget.position = ray.GetPoint(d) + _dragOffset;
                return;
            }
            var click = (at - _pressAt).magnitude < MouseClickPixels;
            switch (_drag)
            {
                case MouseDrag.Move:
                {
                    // A click on 관심종목 picks the row under the press point (the body collider sits just behind the canvas).
                    InstrumentRef row = null;
                    var picked = click && _dragPanel.Content is WatchlistPanel watchlist && watchlist.TryRowAt(_pressPoint, out row);
                    // A click on 뉴스 opens the headline under the press point.
                    NewsRowView headline = null;
                    var tapped = click && _dragPanel.Content is NewsPanel news && news.TryRowAt(_pressPoint, out headline);
                    _dragPanel.EndMove();
                    if (picked) SelectInstrument(row);
                    if (tapped) OpenArticle(headline);
                    break;
                }
                case MouseDrag.Menu: _menu.EndMove(); break;
                case MouseDrag.Resize: _dragPanel.EndResize(); break;
                case MouseDrag.Spin: _dragPanel.EndSpin(); break;
            }
            _drag = MouseDrag.None; _dragPanel = null; _dragTarget = null;
        }
    }
}
