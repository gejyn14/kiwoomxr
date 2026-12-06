using System.Collections.Generic;
using Oculus.Interaction.Input;
using SpatialTrading.Domain;
using UnityEngine;

namespace SpatialTrading.Spread
{
    /// <summary>
    /// Palm dock: the dock's buttons above the left palm; the fixed dock stays. With hand tracking it opens 0.12 m above the
    /// left hand once the palm has faced up (palm normal · world up &gt; 0.7) for 0.4 s, follows the palm past a small
    /// deadband, and closes after the palm has been away for 0.6 s. Without hands (simulator controllers, Mac editor) the T
    /// key or the controller Y button pins the same dock ahead of the head and low. The buttons are a second
    /// <see cref="SpreadDock"/> hosted under the tray root and kept centred on it as it grows and shrinks.
    /// </summary>
    public sealed class PalmTray : MonoBehaviour
    {
        public const float PalmUpDot = 0.7f;
        public const float ShowAfterSeconds = 0.4f;
        public const float HideAfterSeconds = 0.6f;
        public const float LostHandGraceSeconds = 1.5f;
        /// <summary>Palm detection result: Up; Away (a confident left hand whose palm is not up); Unknown (no connected,
        /// high-confidence left hand, or joints missing).</summary>
        public enum PalmState { Up, Away, Unknown }
        /// <summary>Continuous Unknown for this long (s) hides a shown palm dock; shorter drops hold it as it is.</summary>
        public const float AboveHand = 0.12f;
        /// <summary>The tray follows the palm only after it has moved this far (m), so hand tremor does not shake it.</summary>
        public const float FollowDeadband = 0.02f;
        /// <summary>Pinned (no hands) position: ahead of the head, below the eye-plane panels and nearer than the 0.45 m hand
        /// plane (z 0.40), so it is not behind the 주문창 and clicks reach it.</summary>
        public static readonly Vector3 PinnedOffset = new Vector3(0f, -0.17f, 0.40f);

        /// <summary>Palm-pose detection can collide with Quest's system palm gesture; T and the controller Y button
        /// also pin the tray (development aid).</summary>
        [SerializeField] private bool _palmGesture = true;
        [SerializeField] private SpreadWorkspace _workspace;
        [SerializeField] private Transform _root;
        [SerializeField] private SpreadDock _dock;

        private readonly List<IHand> _hands = new List<IHand>();
        private float _nextHandSearch;
        private int _handSearches;
        /// <summary>Hand lookups are scene-wide and allocate: at most this many, backing off 1, 2, 4, 8 s.</summary>
        private const int MaxHandSearches = 5;
        private bool _pinned;
        private bool _palmShown;
        private float _palmUpSince = -1f, _palmAwaySince = -1f, _unknownSince = -1f;
        private Oculus.Interaction.PokeInteractable[] _pokes = new Oculus.Interaction.PokeInteractable[0];
        private Oculus.Interaction.RayInteractable[] _rays = new Oculus.Interaction.RayInteractable[0];

        /// <summary>True while the palm dock is being interacted with (any of its poke or ray interactables hovered or
        /// selected): it then holds position and stays shown. Replaced by tests.</summary>
        internal System.Func<bool> Engaged;
        private bool _placed;
        private Vector3 _placedPalm;

        public bool IsShown => _root != null && _root.gameObject.activeSelf;
        public bool IsPinned => _pinned;
        public bool PalmGesture => _palmGesture;
        public Transform TrayRoot => _root;
        public SpreadDock Dock => _dock;

        public void Configure(SpreadWorkspace workspace, Transform root, SpreadDock dock)
        {
            _workspace = workspace; _root = root; _dock = dock;
        }

        /// <summary>Dock button label for a panel.</summary>
        public static string Abbreviation(PanelId id)
        {
            switch (id)
            {
                case PanelId.Watchlist: return "관심";
                case PanelId.Chart: return "차트";
                case PanelId.OrderBook: return "호가";
                case PanelId.News: return "뉴스";
                case PanelId.Balance: return "잔고";
                case PanelId.Article: return "기사";
                default: return "주문";
            }
        }

        private void Awake()
        {
            if (_workspace != null) _workspace.LayoutChanged += Refresh;
            if (_dock != null)
            {
                _pokes = _dock.GetComponentsInChildren<Oculus.Interaction.PokeInteractable>(true);
                _rays = _dock.GetComponentsInChildren<Oculus.Interaction.RayInteractable>(true);
            }
            if (Engaged == null) Engaged = InteractablesEngaged;
            if (_root != null) _root.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_workspace != null) _workspace.LayoutChanged -= Refresh;
        }

        /// <summary>T key / Y button: pins the tray ahead of the head, or closes it.</summary>
        public void Toggle()
        {
            if (_pinned) Hide();
            else Pin();
        }

        public void Pin()
        {
            _pinned = true;
            Show();
            PlacePinned();
        }

        private bool InteractablesEngaged()
        {
            foreach (var poke in _pokes)
                if (poke != null && (poke.State == Oculus.Interaction.InteractableState.Hover || poke.State == Oculus.Interaction.InteractableState.Select)) return true;
            foreach (var ray in _rays)
                if (ray != null && (ray.State == Oculus.Interaction.InteractableState.Hover || ray.State == Oculus.Interaction.InteractableState.Select)) return true;
            return false;
        }

        public void Hide()
        {
            _pinned = false;
            _palmShown = false;
            _palmUpSince = _palmAwaySince = _unknownSince = -1f;
            _placed = false;
            if (_root != null) _root.gameObject.SetActive(false);
        }

        private void Show()
        {
            if (_root == null) return;
            _root.gameObject.SetActive(true);
            Refresh();
        }

        private void PlacePinned()
        {
            if (_workspace == null || _workspace.Head == null) return;
            var head = _workspace.Head;
            var forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            var yaw = forward.sqrMagnitude > 0.01f ? Quaternion.LookRotation(forward.normalized, Vector3.up) : _workspace.Rotation;
            _root.SetPositionAndRotation(head.position + yaw * PinnedOffset, yaw);
        }

        private void Update()
        {
            if (_workspace != null && !_workspace.HasInputFocus) return; // system menu up: frozen
            if (OVRInput.GetDown(OVRInput.Button.Four)) Toggle(); // controller Y
            if (_pinned || !_palmGesture) return;
            var state = TryPalm(out var palm);
            Step(state, palm, Time.unscaledTime);
        }

        /// <summary>One frame of palm logic. Only a confident Away starts the hide timer; Unknown holds the state and hides
        /// after <see cref="LostHandGraceSeconds"/>, and never shows. While the dock is engaged it neither moves nor hides.</summary>
        internal void Step(PalmState state, Vector3 palm, float now)
        {
            if (_palmShown && Engaged != null && Engaged())
            {
                _palmAwaySince = _unknownSince = -1f;
                return;
            }
            switch (state)
            {
                case PalmState.Up:
                    _palmAwaySince = _unknownSince = -1f;
                    if (_palmUpSince < 0f) _palmUpSince = now;
                    if (!_palmShown && now - _palmUpSince >= ShowAfterSeconds) { _palmShown = true; Show(); }
                    if (_palmShown) FacePalm(palm);
                    break;
                case PalmState.Away:
                    _palmUpSince = _unknownSince = -1f;
                    if (_palmShown)
                    {
                        if (_palmAwaySince < 0f) _palmAwaySince = now;
                        if (now - _palmAwaySince >= HideAfterSeconds) Hide();
                    }
                    break;
                default:
                    _palmUpSince = -1f;
                    if (_palmShown)
                    {
                        if (_unknownSince < 0f) _unknownSince = now;
                        if (now - _unknownSince >= LostHandGraceSeconds) Hide();
                    }
                    break;
            }
        }

        /// <summary>Places the tray above the palm: at once on the first call after each show, then only when the palm has
        /// moved more than <see cref="FollowDeadband"/> from where it was last placed.</summary>
        private void FacePalm(Vector3 palm)
        {
            if (_placed && (palm - _placedPalm).sqrMagnitude <= FollowDeadband * FollowDeadband) return;
            _placed = true;
            _placedPalm = palm;
            var position = palm + Vector3.up * AboveHand;
            var head = _workspace != null && _workspace.Head != null ? _workspace.Head.position : position - Vector3.forward;
            var toward = Vector3.ProjectOnPlane(position - head, Vector3.up);
            var rotation = toward.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(toward.normalized, Vector3.up) : _workspace.Rotation;
            _root.SetPositionAndRotation(position, rotation); // flat: yaw only
        }

        /// <summary>Left hand palm facing up, from wrist/index/middle/pinky joints (no handedness-specific palm axis).</summary>
        private PalmState TryPalm(out Vector3 palm)
        {
            palm = default;
            if (_hands.Count == 0 && _handSearches < MaxHandSearches && Time.unscaledTime >= _nextHandSearch)
            {
                _nextHandSearch = Time.unscaledTime + (1 << _handSearches);
                _handSearches++;
                // Inactive ones too: the rig's hands are found once and then just report IsConnected.
                foreach (var behaviour in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (behaviour is IHand hand && hand.Handedness == Handedness.Left) _hands.Add(hand);
            }
            foreach (var hand in _hands)
            {
                if (hand == null || !hand.IsConnected || !hand.IsHighConfidence) continue;
                if (!hand.GetJointPose(HandJointId.HandWristRoot, out var wrist) ||
                    !hand.GetJointPose(HandJointId.HandIndex1, out var index) ||
                    !hand.GetJointPose(HandJointId.HandMiddle1, out var middle) ||
                    !hand.GetJointPose(HandJointId.HandPinky1, out var pinky)) continue;
                // Left hand: across (index - pinky) × forward (middle - wrist) points out of the palm.
                var normal = Vector3.Cross(index.position - pinky.position, middle.position - wrist.position);
                if (normal.sqrMagnitude < 1e-8f) continue;
                palm = (wrist.position + middle.position) * .5f;
                return Vector3.Dot(normal.normalized, Vector3.up) > PalmUpDot ? PalmState.Up : PalmState.Away;
            }
            return PalmState.Unknown;
        }

        /// <summary>Refreshes the hosted dock and re-centres its canvas on the tray root (its top-right pivot moves as it grows).</summary>
        public void Refresh()
        {
            if (_dock == null || _root == null) return;
            _dock.Refresh();
            var t = _dock.transform;
            t.localRotation = Quaternion.identity;
            t.localScale = Vector3.one * SpreadDock.Scale;
            t.localPosition = new Vector3(_dock.Canvas.sizeDelta.x * .5f * SpreadDock.Scale * .001f,
                SpreadDock.HeightMm * .5f * SpreadDock.Scale * .001f, 0f);
        }
    }
}
