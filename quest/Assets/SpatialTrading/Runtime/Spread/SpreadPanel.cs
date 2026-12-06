using System;
using System.Collections;
using System.Collections.Generic;
using Oculus.Interaction;
using SpatialTrading.Components;
using SpatialTrading.Domain;
using UnityEngine;
using UnityEngine.UI;

namespace SpatialTrading.Spread
{
    /// <summary>
    /// One per spread panel root. Follows its <see cref="Grabbable"/> while held, feeds the <see cref="FlickDetector"/>,
    /// and on release either raises <see cref="Dismissed"/> (a flick) or hands the drop point to the workspace, then
    /// eases into its placed pose. The bottom-right corner handle (its own Grabbable) resizes in whole cells: its
    /// transform and 55 mm grab square sit on the panel corner, the 34 mm triangle mark just inside it.
    /// Rotation: grid panels take the workspace's yaw, flat. A floating panel faces the wearer and tilts toward the eyes
    /// (pitch, clamped), unless its top handle turned it by hand: then it keeps that yaw, flat. Roll is always 0. Scale is the plane's
    /// (<see cref="SpreadLayout.ScaleFor"/>: eye 1, hand 0.7); the canvas keeps 50 mm cells in its own units.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SpreadPanel : MonoBehaviour
    {
        public const float SnapSeconds = 0.12f;
        public const float DismissSeconds = 0.35f;
        public const float DismissDistance = 0.4f;
        public const float DismissScale = 0.6f;
        public const float AppearSeconds = 0.2f;
        /// <summary>Visible corner triangle's square, in metres (panel space), tucked inside the corner.</summary>
        public const float HandleMarkSize = 0.034f;
        /// <summary>The handle's grab collider edge in metres (panel space), centred on the panel corner: about 2.9° at
        /// 1.10 m. Its inner quarter is <see cref="HoloStyle.HandleClearMm"/> square, which no button may reach into.</summary>
        public const float HandleHitSize = 0.055f;
        /// <summary>The spin handle sits this far above the panel's top edge, centred (millimetres, panel space).</summary>
        public const float SpinHandleAboveMm = 40f;
        /// <summary>A spin handle moved right sits this far left of the panel's right edge (millimetres, panel space): half
        /// the corner handle's grab square, half its own, and a 5 mm gap.</summary>
        public const float SpinRightInsetMm = 60f;
        private const float BodyDepth = 0.02f;
        /// <summary>A flying panel moves this far toward the viewer (−z) and draws above its neighbours.</summary>
        public const float FlyLift = 0.03f;
        private const int FlySortBoost = 10;

        [SerializeField] private PanelId _id;
        [SerializeField] private SpreadWorkspace _workspace;
        [SerializeField] private HoloPanel _content;
        [SerializeField] private RectTransform _surface;
        [SerializeField] private CanvasGroup _fade;
        [SerializeField] private BoxCollider _body;
        [SerializeField] private BoxCollider _grabBar;
        [SerializeField] private Grabbable _grabbable;
        [SerializeField] private Transform _handle;
        [SerializeField] private BoxCollider _handleCollider;
        [SerializeField] private Grabbable _handleGrabbable;
        [SerializeField] private CanvasGroup _handleFade;
        [SerializeField] private Graphic _grabMark;
        [SerializeField] private Transform _spinHandle;
        [SerializeField] private BoxCollider _spinCollider;
        [SerializeField] private Grabbable _spinGrabbable;
        [SerializeField] private CanvasGroup _spinFade;
        [SerializeField] private bool _spinBelow;
        [SerializeField] private bool _spinAtRight;

        private readonly FlickDetector _flick = new FlickDetector();
        private readonly List<(float t, Vector3 p)> _trail = new List<(float, Vector3)>();
        /// <summary>A release closer than this to where the grab started is a click or a jitter: the panel goes back to its
        /// own pose instead of being dropped (a drop would float it off the grid and turn it).</summary>
        public const float StillReleaseMeters = 0.03f;
        private Vector3 _grabStart;
        private PanelRect _rect;
        private bool _moving, _resizing, _spinning;
        private Vector3 _spinStart, _spinRight;
        private float _spinStartYaw, _fadeAlpha = 1f, _dim = 1f;
        private int _spinHovers;
        private Vector3 _resizeTopLeft;
        private Vector2Int _lastRequested;
        private Vector3 _snapFrom, _snapTo;
        private float _snapFromScale = 1f, _scale = 1f;
        private float _snapStart = -1f;
        private Coroutine _effect;
        private bool _flying;
        private Canvas _canvas;
        private int _baseSortingOrder;
        private Behaviour[] _grabInteractables;
        private static AudioClip _whoosh;

        /// <summary>A flick released the panel; the vector is the horizontal throw direction (world, normalised).</summary>
        public event Action<SpreadPanel, Vector3> Dismissed;

        public PanelId Id => _id;
        public HoloPanel Content => _content;
        public PanelRect Rect => _rect;
        public Transform Handle => _handle;
        public Transform SpinHandle => _spinHandle;
        public bool IsHeld => _moving || _resizing || _spinning;
        public bool IsAnimating => _effect != null || _snapStart >= 0f;
        /// <summary>Mid dismiss flight: not grabbable, not re-laid out.</summary>
        public bool IsFlying => _flying;

        public void Configure(PanelId id, SpreadWorkspace workspace, HoloPanel content, RectTransform surface, CanvasGroup fade,
            BoxCollider body, BoxCollider grabBar, Grabbable grabbable, Transform handle, BoxCollider handleCollider,
            Grabbable handleGrabbable, CanvasGroup handleFade, Graphic grabMark)
        {
            _grabMark = grabMark;
            _id = id; _workspace = workspace; _content = content; _surface = surface; _fade = fade; _body = body;
            _grabBar = grabBar; _grabbable = grabbable; _handle = handle; _handleCollider = handleCollider;
            _handleGrabbable = handleGrabbable; _handleFade = handleFade;
        }

        /// <summary>Wires the top spin handle. Separate from <see cref="Configure"/>: a scene built before it has none, and
        /// everything here skips a null handle.</summary>
        public void ConfigureSpin(Transform handle, BoxCollider collider, Grabbable grabbable, CanvasGroup fade, bool below, bool right)
        {
            _spinHandle = handle; _spinCollider = collider; _spinGrabbable = grabbable; _spinFade = fade; _spinBelow = below;
            _spinAtRight = right;
        }

        public void Bind(SpreadWorkspace workspace) => _workspace = workspace;

        public bool IsHandle(Collider c) => c != null && c == _handleCollider;

        public bool IsSpinHandle(Collider c) => c != null && c == _spinCollider;

        /// <summary>Sizes the surface, colliders and handle to the rect (cells × 50 mm in panel space; the plane scale
        /// applies on top). Safe in edit mode.</summary>
        public void ApplySize(PanelRect rect)
        {
            _rect = rect;
            _scale = SpreadLayout.ScaleFor(rect.Plane);
            var size = HoloStyle.SizeFor(rect);                       // millimetres
            float w = size.x * 0.001f, h = size.y * 0.001f;           // metres
            if (_surface != null && _surface.sizeDelta != size) _surface.sizeDelta = size;
            if (_body != null)
            {
                // Just behind the canvas plane, so the canvas (poke/ray UI) is always the nearer ray hit.
                _body.size = new Vector3(w, h, BodyDepth);
                _body.center = new Vector3(0f, 0f, BodyDepth * .5f + 0.001f);
            }
            if (_grabBar != null)
            {
                // A short strip on the top edge, in front of the canvas: the ray-grab target.
                // Buttons stay out of its footprint (HoloStyle.GrabStrip*), so a ray never grabs where it means to press.
                // On the 0.7× hand plane it reaches further up, so it is as easy to hit as on an eye-plane panel.
                var overhang = HoloStyle.GrabStripOverhangFor(_scale) * .001f;
                var depth = HoloStyle.GrabStripDepthMm * .001f + overhang;
                _grabBar.size = new Vector3(HoloStyle.GrabStripWidthMm(size.x) * .001f, depth, .012f);
                _grabBar.center = new Vector3(0f, h * .5f + overhang - depth * .5f, -.006f);
            }
            if (_grabMark != null)
                _grabMark.rectTransform.sizeDelta =
                    new Vector2(HoloStyle.GrabMarkWidthMm(HoloStyle.GrabStripWidthMm(size.x)), HoloStyle.GrabMarkHeightMm);
            if (_handle != null && !_resizing) ResetHandle();
            if (_spinHandle != null && !_spinning) ResetSpinHandle();
        }

        /// <summary>Places the panel at its snapped pose and plane scale; eases both there in <see cref="SnapSeconds"/>
        /// when animated.</summary>
        public void Place(PanelRect rect, Vector3 position, Quaternion rotation, bool animate)
        {
            ApplySize(rect);
            transform.rotation = rotation;
            if (_moving) return; // the hand owns the position until release
            var current = transform.localScale.x;
            if (!animate || !gameObject.activeInHierarchy ||
                ((transform.position - position).sqrMagnitude < 1e-8f && Mathf.Approximately(current, _scale)))
            {
                transform.position = position;
                if (_effect == null) transform.localScale = Vector3.one * _scale; // a running flourish scales on its own
                _snapStart = -1f;
                return;
            }
            _snapFrom = transform.position;
            _snapFromScale = current;
            _snapTo = position;
            _snapStart = Time.unscaledTime;
        }

        private void OnEnable()
        {
            if (_grabbable != null) _grabbable.WhenPointerEventRaised += OnBodyPointer;
            if (_handleGrabbable != null) _handleGrabbable.WhenPointerEventRaised += OnHandlePointer;
            if (_spinGrabbable != null) _spinGrabbable.WhenPointerEventRaised += OnSpinPointer;
            SetSpinLit();
        }

        private void OnDisable()
        {
            if (_grabbable != null) _grabbable.WhenPointerEventRaised -= OnBodyPointer;
            if (_handleGrabbable != null) _handleGrabbable.WhenPointerEventRaised -= OnHandlePointer;
            if (_spinGrabbable != null) _spinGrabbable.WhenPointerEventRaised -= OnSpinPointer;
            _moving = _resizing = _spinning = false;
            _spinHovers = 0;
            _snapStart = -1f;
            if (_effect != null) StopCoroutine(_effect);
            _effect = null;
            EndFlightState();
        }

        private void OnBodyPointer(PointerEvent e)
        {
            switch (e.Type)
            {
                case PointerEventType.Hover: _hovers++; SetGrabMarkLit(); break;
                case PointerEventType.Unhover: _hovers = Mathf.Max(0, _hovers - 1); SetGrabMarkLit(); break;
                case PointerEventType.Select: BeginMove(); break;
                case PointerEventType.Unselect: EndMove(); break;
                case PointerEventType.Cancel: EndMove(false); break;
            }
        }

        /// <summary>Hovering pointers on the body grabbable (ray on the strip, or a hand near the panel).</summary>
        private int _hovers;

        private void SetGrabMarkLit()
        {
            if (_grabMark == null) return;
            var c = _grabMark.color;
            c.a = _hovers > 0 || _moving ? HoloStyle.GrabMarkHoverAlpha : HoloStyle.GrabMarkAlpha;
            _grabMark.color = c;
        }

        private void OnHandlePointer(PointerEvent e)
        {
            switch (e.Type)
            {
                case PointerEventType.Select: BeginResize(); break;
                case PointerEventType.Unselect:
                case PointerEventType.Cancel:
                    if (_resizing) EndResize();
                    else if (_handle != null) ResetHandle();
                    break;
            }
        }

        private void OnSpinPointer(PointerEvent e)
        {
            switch (e.Type)
            {
                case PointerEventType.Hover: _spinHovers++; SetSpinLit(); break;
                case PointerEventType.Unhover: _spinHovers = Mathf.Max(0, _spinHovers - 1); SetSpinLit(); break;
                case PointerEventType.Select: BeginSpin(); break;
                case PointerEventType.Unselect:
                case PointerEventType.Cancel:
                    if (_spinning) EndSpin();
                    else if (_spinHandle != null) ResetSpinHandle(); // a refused begin leaves the SDK-moved handle off its spot
                    break;
            }
        }

        /// <summary>Dim until a pointer hovers or holds it.</summary>
        private void SetSpinLit()
        {
            if (_spinFade == null) return;
            var lit = _spinHovers > 0 || _spinning ? HoloStyle.GrabMarkHoverAlpha : HoloStyle.GrabMarkAlpha;
            _spinFade.alpha = lit * _fadeAlpha * _dim;
        }

        /// <summary>Starts a spin from the top handle. Refused mid move, resize or flight. The handle's start spot and the
        /// panel's horizontal right axis are frozen, so the turn cannot feed back through the handle riding the panel.</summary>
        public bool BeginSpin()
        {
            if (_spinning || _moving || _resizing || _flying || _workspace == null || _spinHandle == null) return false;
            if (_effect != null) Settle();
            _spinning = true;
            _snapStart = -1f;
            _spinStart = _spinHandle.position;
            var right = transform.right;
            right.y = 0f;
            _spinRight = right.sqrMagnitude > 1e-6f ? right.normalized : Vector3.right;
            _spinStartYaw = transform.eulerAngles.y;
            SetSpinLit();
            return true;
        }

        public void EndSpin()
        {
            if (!_spinning) return;
            _spinning = false;
            SetSpinLit();
            var moved = _spinHandle != null ? (_spinHandle.position - _spinStart).magnitude : 0f;
            // A tap on a grid panel puts it back instead of floating it.
            if (moved < StillReleaseMeters && !_workspace.IsFloating(_id)) _workspace.Return(_id);
            else _workspace.SetSpin(_id, transform.eulerAngles.y);
            if (_spinHandle != null) ResetSpinHandle();
        }

        /// <summary>Spin handle centre in panel space (metres) for a panel <paramref name="w"/> × <paramref name="h"/> metres
        /// drawn at <paramref name="planeScale"/>: beyond the top (or bottom) edge, centred or, with <paramref name="right"/>,
        /// clear of the corner handle. The handle is drawn at 1 / planeScale, so it is the same 55 mm in the world on every
        /// plane; at 1× it sits 40 mm out, and on the hand plane far enough out to clear the taller grab strip.</summary>
        public static Vector2 SpinHandleOffset(float w, float h, bool below, bool right, float planeScale)
        {
            var out_ = HoloStyle.GrabStripOverhangFor(planeScale) + (SpinHandleAboveMm - HoloStyle.GrabStripOverhangMm) / planeScale;
            var inset = (SpinRightInsetMm - HandleHitSize * 500f) + HandleHitSize * 500f / planeScale;
            return new Vector2(right ? w * .5f - inset * 0.001f : 0f, (below ? -1f : 1f) * (h * .5f + out_ * 0.001f));
        }

        private void ResetSpinHandle()
        {
            var size = HoloStyle.SizeFor(_rect) * 0.001f;
            var at = SpinHandleOffset(size.x, size.y, _spinBelow, _spinAtRight, _scale);
            _spinHandle.localPosition = new Vector3(at.x, at.y, -.004f);
            _spinHandle.localRotation = Quaternion.identity;
            _spinHandle.localScale = Vector3.one / _scale;
        }

        /// <summary>Starts a move. Refused only mid-flight (the grab interactables are off then anyway); a fade-in is
        /// finished at once so the hand and the grid agree. Returns whether the move started.</summary>
        public bool BeginMove()
        {
            if (_moving || _spinning || _flying || _workspace == null) return false;
            if (_effect != null) Settle();
            _moving = true;
            SetGrabMarkLit();
            _snapStart = -1f;
            _trail.Clear();
            var p = transform.position;
            var t = Time.unscaledTime;
            _flick.Begin(t, p.x, p.y, p.z);
            _trail.Add((t, p));
            _grabStart = p;
            return true;
        }

        /// <param name="allowFlick">False when the grab was cancelled by the system rather than released.</param>
        public void EndMove(bool allowFlick = true)
        {
            if (!_moving) return;
            Sample();
            _moving = false;
            SetGrabMarkLit();
            var t = Time.unscaledTime;
            if (allowFlick && _flick.ReleaseIsFlick(t)) Dismissed?.Invoke(this, ThrowDirection(t));
            else if ((transform.position - _grabStart).sqrMagnitude < StillReleaseMeters * StillReleaseMeters) _workspace.Return(_id);
            else _workspace.Drop(_id, transform.position);
        }

        /// <summary>Starts a corner-handle resize (same rules as <see cref="BeginMove"/>).</summary>
        public bool BeginResize()
        {
            if (_resizing || _moving || _spinning || _flying || _workspace == null) return false;
            if (_effect != null) Settle();
            _resizing = true;
            _lastRequested = new Vector2Int(_rect.Width, _rect.Height);
            var size = HoloStyle.SizeFor(_rect) * (0.001f * _scale);
            _resizeTopLeft = transform.position + transform.rotation * new Vector3(-size.x * .5f, size.y * .5f, 0f);
            return true;
        }

        /// <summary>Ends whatever the hands are doing to the panel as a system cancel would: a move settles through
        /// <see cref="EndMove"/> without a flick (dropped where it is, or put back if it barely moved), a resize keeps its
        /// size, a spin keeps its angle. Called when the app loses input focus.</summary>
        public void EndHold()
        {
            EndMove(false);
            EndResize();
            EndSpin();
        }

        public void EndResize()
        {
            if (!_resizing) return;
            _resizing = false;
            if (_handle != null) ResetHandle();
        }

        private void ResetHandle()
        {
            var size = HoloStyle.SizeFor(_rect) * 0.001f;
            _handle.localPosition = new Vector3(size.x * .5f, -size.y * .5f, -.004f);
            _handle.localRotation = Quaternion.identity;
            _handle.localScale = Vector3.one;
        }

        private void Sample()
        {
            var p = transform.position;
            var t = Time.unscaledTime;
            _flick.Sample(t, p.x, p.y, p.z);
            _trail.Add((t, p));
            while (_trail.Count > 2 && _trail[0].t < t - FlickDetector.WindowSeconds) _trail.RemoveAt(0);
        }

        private Vector3 ThrowDirection(float now)
        {
            var from = _trail.Count > 0 ? _trail[0].p : transform.position;
            var d = transform.position - from;
            d.y = 0f;
            return d.sqrMagnitude > 1e-6f ? d.normalized : transform.rotation * Vector3.right;
        }

        private void LateUpdate()
        {
            if (_workspace == null) return;
            if (_moving)
            {
                // Turned toward the wearer and tilted toward the eyes even mid-grab, so the release pose is what the hand
                // sees. A panel turned by hand keeps its angle.
                if (_workspace.IsSpun(_id))
                {
                    // The body's free transformer lets the wrist turn the panel; a hand-turned panel keeps its stored angle.
                    _workspace.PoseFor(_id, out _, out var stored);
                    transform.rotation = stored;
                }
                else
                {
                    var head = _workspace.Head;
                    if (head != null)
                    {
                        var p = transform.position;
                        var hp = head.position;
                        var fallbackYaw = _workspace.Rotation.eulerAngles.y;
                        var (cx, cz) = FreePlacement.ClampDistance(hp.x, hp.z, p.x, p.z, fallbackYaw);
                        var horizontal = Mathf.Sqrt((cx - hp.x) * (cx - hp.x) + (cz - hp.z) * (cz - hp.z));
                        transform.rotation = Quaternion.Euler(FreePlacement.TiltDeg(hp.y, p.y, horizontal),
                            FreePlacement.FacingYawDeg(hp.x, hp.z, cx, cz, fallbackYaw), 0f);
                    }
                    else transform.rotation = _workspace.Rotation;
                }
                Sample();
            }
            if (_spinning && _spinHandle != null)
            {
                var drag = Vector3.Dot(_spinHandle.position - _spinStart, _spinRight);
                transform.rotation = Quaternion.Euler(0f, _spinStartYaw + FreePlacement.SpinDeg(drag), 0f);
                _spinHandle.rotation = transform.rotation; // the handle rides the panel; its own turn is undone
            }
            if (_resizing)
            {
                _handle.rotation = transform.rotation; // the panel's own yaw: a floating panel faces the wearer
                var d = Quaternion.Inverse(transform.rotation) * (_handle.position - _resizeTopLeft);
                var cell = SpreadLayout.CellMetersFor(_rect.Plane);
                // The handle rides on the bottom-right corner, so its offset from the top-left is the wanted size.
                var want = new Vector2Int(Mathf.Max(1, Mathf.RoundToInt(d.x / cell)),
                                          Mathf.Max(1, Mathf.RoundToInt(-d.y / cell)));
                if (want != _lastRequested)
                {
                    _lastRequested = want;
                    _workspace.Resize(_id, want.x, want.y);
                }
            }
            if (_snapStart >= 0f)
            {
                var k = Mathf.Clamp01((Time.unscaledTime - _snapStart) / SnapSeconds);
                var e = 1f - (1f - k) * (1f - k) * (1f - k); // ease-out cubic
                transform.position = Vector3.LerpUnclamped(_snapFrom, _snapTo, e);
                if (_effect == null) transform.localScale = Vector3.one * Mathf.LerpUnclamped(_snapFromScale, _scale, e);
                if (k >= 1f) _snapStart = -1f;
            }
        }

        /// <summary>The dismiss flourish: flies 0.4 m along <paramref name="direction"/>, fades out and shrinks to 0.6×
        /// in 0.35 s with a procedural whoosh, then deactivates the panel.</summary>
        public void FlyAway(Vector3 direction)
        {
            _moving = _resizing = _spinning = false;
            _snapStart = -1f;
            if (!gameObject.activeInHierarchy) return;
            if (_effect != null) StopCoroutine(_effect);
            BeginFlightState();
            AudioSource.PlayClipAtPoint(Whoosh, transform.position, .7f);
            _effect = StartCoroutine(Fly(direction.sqrMagnitude > 1e-6f ? direction.normalized : transform.rotation * Vector3.right));
        }

        /// <summary>No grabs during the flight (ISDK would otherwise move the transform under the animation and leave the
        /// panel off the grid), and the panel draws over its neighbours instead of interleaving with them.</summary>
        private void BeginFlightState()
        {
            _flying = true;
            SetGrabEnabled(false);
            if (Canvas != null) { _baseSortingOrder = _canvas.sortingOrder; _canvas.sortingOrder = _baseSortingOrder + FlySortBoost; }
        }

        private void EndFlightState()
        {
            if (!_flying) return;
            _flying = false;
            SetGrabEnabled(true);
            if (Canvas != null) _canvas.sortingOrder = _baseSortingOrder;
        }

        private Canvas Canvas => _canvas != null ? _canvas : (_surface != null ? _canvas = _surface.GetComponent<Canvas>() : null);

        /// <summary>The SDK's grab interactables on the body and the corner handle (not the canvas poke/ray ones).</summary>
        private void SetGrabEnabled(bool on)
        {
            if (_grabInteractables == null)
            {
                var found = new List<Behaviour>();
                foreach (var b in GetComponentsInChildren<MonoBehaviour>(true))
                    if (b is IInteractable && (_surface == null || !b.transform.IsChildOf(_surface))) found.Add(b);
                _grabInteractables = found.ToArray();
            }
            foreach (var b in _grabInteractables) if (b != null) b.enabled = on;
        }

        /// <summary>Re-activates a restored panel with a short fade and grow back to full size.</summary>
        public void Appear()
        {
            if (_effect != null) StopCoroutine(_effect);
            _effect = null;
            EndFlightState();
            gameObject.SetActive(true);
            _effect = StartCoroutine(FadeIn());
        }

        private IEnumerator Fly(Vector3 direction)
        {
            var start = transform.position;
            var toward = transform.rotation * Vector3.back; // toward the viewer
            var t0 = Time.unscaledTime;
            while (true)
            {
                var k = Mathf.Clamp01((Time.unscaledTime - t0) / DismissSeconds);
                var e = 1f - (1f - k) * (1f - k);
                transform.position = start + direction * (DismissDistance * e) + toward * (FlyLift * Mathf.Min(1f, k * 4f));
                transform.localScale = Vector3.one * (_scale * Mathf.Lerp(1f, DismissScale, e));
                SetAlpha(1f - e);
                if (k >= 1f) break;
                yield return null;
            }
            _effect = null;
            EndFlightState();
            gameObject.SetActive(false);
            transform.localScale = Vector3.one * _scale;
            SetAlpha(1f);
        }

        private IEnumerator FadeIn()
        {
            var t0 = Time.unscaledTime;
            while (true)
            {
                var k = Mathf.Clamp01((Time.unscaledTime - t0) / AppearSeconds);
                var e = 1f - (1f - k) * (1f - k);
                transform.localScale = Vector3.one * (_scale * Mathf.Lerp(DismissScale, 1f, e));
                SetAlpha(e);
                if (k >= 1f) break;
                yield return null;
            }
            transform.localScale = Vector3.one * _scale;
            SetAlpha(1f);
            _effect = null;
        }

        /// <summary>Clears any half-finished flourish (reset, or a grab during the fade-in).</summary>
        public void Settle()
        {
            if (_effect != null) StopCoroutine(_effect);
            _effect = null;
            EndFlightState();
            transform.localScale = Vector3.one * _scale;
            SetAlpha(1f);
        }

        /// <summary>Dims the whole panel (system menu up). Multiplies into the dismiss/restore fade, so a flourish running
        /// meanwhile still ends where it should.</summary>
        public void SetDim(float alpha)
        {
            _dim = Mathf.Clamp01(alpha);
            SetAlpha(_fadeAlpha);
        }

        private void SetAlpha(float a)
        {
            if (_fade != null) _fade.alpha = a * _dim;
            if (_handleFade != null) _handleFade.alpha = a * _dim;
            _fadeAlpha = a;
            SetSpinLit();
        }

        /// <summary>0.25 s of white noise through a band-pass whose centre falls from 2.4 kHz to 300 Hz. No asset file.</summary>
        public static AudioClip Whoosh
        {
            get
            {
                if (_whoosh != null) return _whoosh;
                const int rate = 44100;
                const float seconds = .25f;
                var n = Mathf.RoundToInt(rate * seconds);
                var data = new float[n];
                var random = new System.Random(7);
                float low = 0f, band = 0f, peak = 1e-6f;
                const float damping = 1f / 1.6f; // 1/Q
                for (var i = 0; i < n; i++)
                {
                    var k = (float)i / n;
                    var fc = 2400f * Mathf.Pow(300f / 2400f, k);
                    var f = 2f * Mathf.Sin(Mathf.PI * fc / rate);
                    var x = (float)(random.NextDouble() * 2.0 - 1.0);
                    low += f * band;
                    var high = x - low - damping * band;
                    band += f * high;
                    var envelope = Mathf.Min(1f, k / .12f) * Mathf.Pow(1f - k, 1.5f);
                    data[i] = band * envelope;
                    peak = Mathf.Max(peak, Mathf.Abs(data[i]));
                }
                for (var i = 0; i < n; i++) data[i] *= .6f / peak;
                _whoosh = AudioClip.Create("Whoosh", n, 1, rate, false);
                _whoosh.SetData(data, 0);
                return _whoosh;
            }
        }
    }
}
