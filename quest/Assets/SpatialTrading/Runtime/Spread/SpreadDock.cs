using System;
using SpatialTrading.Components;
using SpatialTrading.Domain;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpatialTrading.Spread
{
    /// <summary>
    /// Always-visible restore dock under the left end of the eye row: one button per dismissed panel (short name), then
    /// "기본 배치로" and the app menu button (메뉴) last. It grows to the right with its content, stays flat and follows the
    /// workspace origin and rotation.
    /// The editor's mouse fallback reaches the buttons through <see cref="TryPress"/> (one collider each).
    /// </summary>
    public sealed class SpreadDock : MonoBehaviour
    {
        public const float PadMm = 12f;
        public const float GapMm = 8f;
        public const float ButtonMm = 64f;
        public const float ResetWidthMm = 150f;
        public const float ButtonHeightMm = 55f;
        public const float HeightMm = 60f;
        /// <summary>Top-left corner in workspace space: left edge at the eye row's x = −13 cells, top 5 mm under its bottom.</summary>
        public static readonly Vector3 LocalTopLeft = new Vector3(-13 * SpreadLayout.CellMeters, -7 * SpreadLayout.CellMeters - 0.005f, SpreadWorkspace.EyeDistance);

        public enum EntryKind { Panel, Reset, Menu }

        [Serializable]
        public sealed class Entry
        {
            public EntryKind Kind;
            public PanelId Id;
            public Button Button;
            public RectTransform Rect;
            public BoxCollider Collider;
        }

        [SerializeField] private SpreadWorkspace _workspace;
        [SerializeField] private RectTransform _canvas;
        [SerializeField] private Entry[] _entries = new Entry[0];
        [SerializeField] private CanvasGroup _group;

        public RectTransform Canvas => _canvas;
        public Entry[] Entries => _entries;
        /// <summary>The 메뉴 button: the app menu opens just above it.</summary>
        public RectTransform MenuButtonRect => Array.Find(_entries, e => e != null && e.Kind == EntryKind.Menu)?.Rect;

        /// <summary>Builds one button (and collider) per panel, the reset button and the menu button; the scene generator
        /// saves them. The menu button reads ⚙ when the font has the glyph, otherwise 메뉴.</summary>
        public void Configure(SpreadWorkspace workspace, RectTransform canvas, TMP_FontAsset font = null)
        {
            _workspace = workspace;
            _canvas = canvas;
            canvas.pivot = canvas.anchorMin = canvas.anchorMax = new Vector2(0f, 1f);
            canvas.anchoredPosition = Vector2.zero;
            _group = Group();
            var list = new System.Collections.Generic.List<Entry>();
            foreach (PanelId id in Enum.GetValues(typeof(PanelId))) if (SpreadLayout.Docked(id)) list.Add(Build(EntryKind.Panel, id, PalmTray.Abbreviation(id), ButtonMm, font));
            list.Add(Build(EntryKind.Reset, default, "기본 배치로", ResetWidthMm, font));
            list.Add(Build(EntryKind.Menu, default, font != null && font.HasCharacter('\u2699') ? "\u2699" : "메뉴", ButtonMm, font));
            _entries = list.ToArray();
            Refresh();
        }

        private Entry Build(EntryKind kind, PanelId id, string text, float width, TMP_FontAsset font)
        {
            var name = kind == EntryKind.Reset ? "Dock reset" : kind == EntryKind.Menu ? "Dock menu" : "Dock " + id;
            var button = Holo.Button(_canvas, name);
            var rect = (RectTransform)button.transform;
            rect.sizeDelta = new Vector2(width, ButtonHeightMm);
            var label = Holo.Text(rect, "Label", font, 20f, HoloStyle.Ink, TextAlignmentOptions.Center);
            label.text = text;
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
            var holder = new GameObject(name + " collider");
            holder.transform.SetParent(transform, false);
            return new Entry { Kind = kind, Id = id, Button = button, Rect = rect, Collider = holder.AddComponent<BoxCollider>() };
        }

        private void Awake()
        {
            foreach (var entry in _entries)
            {
                if (entry?.Button == null) continue;
                var captured = entry;
                Holo.OnClick(entry.Button, () => Activate(captured));
            }
            if (_workspace != null) _workspace.LayoutChanged += Refresh;
        }

        private void OnDestroy()
        {
            if (_workspace != null) _workspace.LayoutChanged -= Refresh;
        }

        private void Activate(Entry entry)
        {
            if (_workspace == null) return;
            switch (entry.Kind)
            {
                case EntryKind.Reset: _workspace.Reset(); break;
                case EntryKind.Menu: _workspace.ToggleMenu(); break;
                default: _workspace.Restore(entry.Id); break;
            }
        }

        /// <summary>Dims the whole dock (system menu up); 1 is full brightness.</summary>
        public void SetDim(float alpha)
        {
            var group = Group();
            if (group != null) group.alpha = Mathf.Clamp01(alpha);
        }

        /// <summary>The dock canvas's CanvasGroup, added if a scene saved before it has none.</summary>
        private CanvasGroup Group()
        {
            if (_group != null || _canvas == null) return _group;
            _group = _canvas.GetComponent<CanvasGroup>();
            if (_group == null) _group = _canvas.gameObject.AddComponent<CanvasGroup>();
            return _group;
        }

        /// <summary>Mouse fallback: presses the button whose collider this is (its own click path, tick included).</summary>
        public bool TryPress(Collider c)
        {
            if (c == null) return false;
            foreach (var entry in _entries)
            {
                if (entry?.Collider != c || !c.gameObject.activeInHierarchy) continue;
                entry.Button.onClick.Invoke();
                return true;
            }
            return false;
        }

        /// <summary>Shows a button for each dismissed panel, then "기본 배치로" and 메뉴 (always), and sizes the dock to fit.</summary>
        public void Refresh()
        {
            if (_canvas == null) return;
            var x = PadMm;
            var count = 0;
            foreach (var entry in _entries)
            {
                if (entry?.Rect == null) continue;
                var on = entry.Kind != EntryKind.Panel || (_workspace != null && _workspace.Layout.IsDismissed(entry.Id));
                entry.Button.gameObject.SetActive(on);
                if (entry.Collider != null) entry.Collider.gameObject.SetActive(on);
                if (!on) continue;
                if (entry.Kind == EntryKind.Panel) count++;
                var width = entry.Rect.sizeDelta.x;
                Holo.Place(entry.Button, x, (HeightMm - ButtonHeightMm) * .5f, width, ButtonHeightMm);
                if (entry.Collider != null)
                {
                    entry.Collider.transform.localPosition = Vector3.zero;
                    entry.Collider.transform.localRotation = Quaternion.identity;
                    entry.Collider.center = new Vector3((x + width * .5f) * .001f, -HeightMm * .5f * .001f, 0f);
                    entry.Collider.size = new Vector3(width * .001f, ButtonHeightMm * .001f, .01f);
                }
                x += width + GapMm;
            }
            _canvas.sizeDelta = new Vector2(SpreadLayout.DockWidthMm(count), HeightMm);
        }

        /// <summary>Re-seats the dock on the workspace origin and rotation (called with the panels' placement).</summary>
        public void Place()
        {
            if (_workspace == null) return;
            transform.SetPositionAndRotation(_workspace.Origin + _workspace.Rotation * LocalTopLeft, _workspace.Rotation);
        }
    }
}
