using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using SpatialTrading.Components;
using SpatialTrading.Domain;
using SpatialTrading.Spread;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SpatialTrading.Tests
{
    /// <summary>
    /// Unity-only (GameObjects, uGUI): run by the Unity test runner, excluded from tests/Domain/Domain.Tests.csproj.
    /// </summary>
    public sealed class PalmDockTests
    {
        private readonly List<Object> _made = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _made) if (o != null) Object.DestroyImmediate(o);
            _made.Clear();
        }

        private sealed class Spread
        {
            public SpreadWorkspace Workspace;
            public SpreadDock Dock;
            public PalmTray Tray;
            public AppMenu Menu;
        }

        private GameObject Make(string name, params Type[] components)
        {
            var go = new GameObject(name, components);
            _made.Add(go);
            return go;
        }

        private static SpreadDock BuildDock(GameObject root, SpreadWorkspace workspace)
        {
            var surface = new GameObject("Dock surface", typeof(RectTransform), typeof(Canvas));
            surface.transform.SetParent(root.transform, false);
            surface.transform.localScale = Vector3.one * .001f;
            var dock = root.AddComponent<SpreadDock>();
            dock.Configure(workspace, (RectTransform)surface.transform);
            return dock;
        }

        /// <summary>A workspace with one panel (관심종목), the fixed dock, the menu and a tray hosting a palm dock, all started.</summary>
        private Spread Build()
        {
            var head = Make("Head").transform;
            head.SetPositionAndRotation(new Vector3(.3f, 1.5f, -.2f), Quaternion.Euler(0f, 20f, 0f));
            var workspace = Make("Spread").AddComponent<SpreadWorkspace>();

            var panelRoot = Make("Panel " + PanelId.Watchlist);
            var content = new GameObject("Watchlist content", typeof(RectTransform));
            content.transform.SetParent(panelRoot.transform, false);
            var panel = panelRoot.AddComponent<SpreadPanel>();
            Set(panel, "_id", PanelId.Watchlist);
            Set(panel, "_workspace", workspace);
            Set(panel, "_content", content.AddComponent<WatchlistPanel>());
            var fade = new GameObject("Watchlist fade", typeof(RectTransform), typeof(CanvasGroup));
            fade.transform.SetParent(panelRoot.transform, false);
            Set(panel, "_fade", fade.GetComponent<CanvasGroup>());
            var handleFade = new GameObject("Watchlist handle fade", typeof(RectTransform), typeof(CanvasGroup));
            handleFade.transform.SetParent(panelRoot.transform, false);
            Set(panel, "_handleFade", handleFade.GetComponent<CanvasGroup>());

            var dock = BuildDock(Make("Dock"), workspace);
            var menu = Make("App Menu").AddComponent<AppMenu>();
            menu.Configure(null);

            var trayObject = Make("Tray");
            var tray = trayObject.AddComponent<PalmTray>();
            var trayRoot = new GameObject("Palm Tray");
            trayRoot.transform.SetParent(trayObject.transform, false);
            var palmRoot = new GameObject("Palm Dock");
            palmRoot.transform.SetParent(trayRoot.transform, false);
            var palmDock = BuildDock(palmRoot, workspace);
            tray.Configure(workspace, trayRoot.transform, palmDock);

            var interactors = new[] { Make("Poke interactor"), Make("Ray interactor"), Make("Grab interactor") };
            workspace.Configure(head, null, null, tray, new[] { panel }, dock, menu, interactors);
            Invoke(workspace, "Awake");
            Invoke(dock, "Awake");
            Invoke(palmDock, "Awake");
            Invoke(tray, "Awake");
            Invoke(workspace, "Start");
            return new Spread { Workspace = workspace, Dock = dock, Tray = tray, Menu = menu };
        }

        private static void Set(object target, string field, object value) =>
            target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

        private static void Invoke(object target, string method, params object[] args) =>
            target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);

        /// <summary>Shown the way the palm path shows it (not pinned).</summary>
        private static void ShowForPalm(Spread s)
        {
            Set(s.Tray, "_palmShown", true);
            Invoke(s.Tray, "Show");
        }

        /// <summary>Dismisses a panel in the layout and raises LayoutChanged. SpreadWorkspace.Dismiss does both but also plays
        /// its flight sound, which logs an error in edit mode; the existing tests dismiss through the layout the same way.</summary>
        private static void Dismiss(Spread s, PanelId id)
        {
            s.Workspace.Layout.Dismiss(id);
            var changed = (Action)typeof(SpreadWorkspace).GetField("LayoutChanged", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(s.Workspace);
            changed?.Invoke();
        }

        private static Vector3 CanvasCentre(SpreadDock dock)
        {
            var corners = new Vector3[4];
            dock.Canvas.GetWorldCorners(corners);
            return (corners[0] + corners[2]) * .5f;
        }

        private static void AssertCentred(Spread s) =>
            Assert.That((CanvasCentre(s.Tray.Dock) - s.Tray.TrayRoot.position).magnitude, Is.LessThan(1e-4f));

        [Test]
        public void Palm_gesture_is_on_by_default() =>
            Assert.That(Make("t").AddComponent<PalmTray>().PalmGesture, Is.True);

        [Test]
        public void Palm_dock_has_the_dock_entries()
        {
            var s = Build();
            Assert.That(s.Tray.Dock.Entries.Select(e => e.Kind), Is.EqualTo(s.Dock.Entries.Select(e => e.Kind)));
            Assert.That(s.Tray.Dock.Entries.Last().Kind, Is.EqualTo(SpreadDock.EntryKind.Menu));
            s.Tray.Pin();
            Assert.That(s.Tray.Dock.transform.localScale.x, Is.EqualTo(SpreadDock.Scale).Within(1e-6f));
        }

        [Test]
        public void Palm_dock_stays_centred_as_it_grows()
        {
            var s = Build();
            s.Tray.Pin();
            AssertCentred(s);
            Assert.That(s.Tray.Dock.Canvas.sizeDelta.x, Is.EqualTo(SpreadLayout.DockWidthMm(0)));
            Dismiss(s, PanelId.Watchlist);
            AssertCentred(s);
            Assert.That(s.Tray.Dock.Canvas.sizeDelta.x, Is.EqualTo(SpreadLayout.DockWidthMm(1)));
        }

        [Test]
        public void Palm_dock_ignores_small_hand_moves()
        {
            var s = Build();
            s.Tray.Pin(); s.Tray.Hide(); ShowForPalm(s);
            var p = new Vector3(.1f, 1.0f, .4f);
            Invoke(s.Tray, "FacePalm", p);
            var at = s.Tray.TrayRoot.position;
            Assert.That((at - (p + Vector3.up * PalmTray.AboveHand)).magnitude, Is.LessThan(1e-5f));
            Invoke(s.Tray, "FacePalm", p + new Vector3(.015f, 0f, 0f));
            Assert.That((s.Tray.TrayRoot.position - at).magnitude, Is.LessThan(1e-6f), "under the deadband");
            Invoke(s.Tray, "FacePalm", p + new Vector3(.03f, 0f, 0f));
            Assert.That((s.Tray.TrayRoot.position - at).magnitude, Is.GreaterThan(.02f), "over the deadband");
        }

        [Test]
        public void Palm_dock_buttons_act_like_the_dock()
        {
            var s = Build();
            s.Tray.Pin();
            Dismiss(s, PanelId.Watchlist);
            Assert.That(s.Workspace.Layout.IsDismissed(PanelId.Watchlist), Is.True);
            var watchlist = s.Tray.Dock.Entries.First(e => e.Kind == SpreadDock.EntryKind.Panel && e.Id == PanelId.Watchlist);
            Assert.That(s.Tray.Dock.TryPress(watchlist.Collider), Is.True);
            Assert.That(s.Workspace.Layout.IsDismissed(PanelId.Watchlist), Is.False, "restored");

            Dismiss(s, PanelId.Watchlist);
            var reset = s.Tray.Dock.Entries.First(e => e.Kind == SpreadDock.EntryKind.Reset);
            Assert.That(s.Tray.Dock.TryPress(reset.Collider), Is.True);
            Assert.That(s.Workspace.Layout.IsDismissed(PanelId.Watchlist), Is.False, "layout reset");
        }

        [Test]
        public void Palm_menu_opens_above_the_fixed_dock()
        {
            var s = Build();
            s.Tray.Pin();
            var menu = s.Tray.Dock.Entries.Last();
            Assert.That(s.Tray.Dock.TryPress(menu.Collider), Is.True);
            Assert.That(s.Menu.IsOpen, Is.True);
            var corners = new Vector3[4];
            s.Dock.MenuButtonRect.GetWorldCorners(corners);
            var buttonTopRight = corners[2];
            s.Menu.Canvas.GetWorldCorners(corners);
            var d = Quaternion.Inverse(s.Workspace.Rotation) * (corners[3] - buttonTopRight);
            Assert.That(d.x, Is.EqualTo(0f).Within(1e-4f), "right edges line up with the fixed dock's 메뉴");
            Assert.That(d.y, Is.EqualTo(AppMenu.LiftMm * .001f).Within(1e-4f));
            Assert.That(d.z, Is.EqualTo(-AppMenu.NearerMm * .001f).Within(1e-4f));
        }

        [Test]
        public void Focus_lost_dims_the_palm_dock()
        {
            var s = Build();
            s.Workspace.SetInputFocus(false);
            var group = s.Tray.Dock.Canvas.GetComponent<CanvasGroup>();
            Assert.That(group.alpha, Is.EqualTo(SpreadWorkspace.UnfocusedAlpha));
            s.Workspace.SetInputFocus(true);
            Assert.That(group.alpha, Is.EqualTo(1f));
        }

        private static void Step(Spread s, PalmTray.PalmState state, Vector3 palm, float now) =>
            Invoke(s.Tray, "Step", state, palm, now);

        private static void SetEngaged(Spread s, Func<bool> engaged) =>
            typeof(PalmTray).GetField("Engaged", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(s.Tray, engaged);

        [Test]
        public void Pressing_the_palm_docks_reset_keeps_a_palm_shown_dock_shown()
        {
            var s = Build();
            ShowForPalm(s);
            var reset = s.Tray.Dock.Entries.First(e => e.Kind == SpreadDock.EntryKind.Reset);
            Assert.That(s.Tray.Dock.TryPress(reset.Collider), Is.True);
            Assert.That(s.Tray.IsShown, Is.True);
        }

        [Test]
        public void Pressing_the_palm_docks_reset_keeps_a_pinned_dock_pinned()
        {
            var s = Build();
            s.Tray.Pin();
            var reset = s.Tray.Dock.Entries.First(e => e.Kind == SpreadDock.EntryKind.Reset);
            Assert.That(s.Tray.Dock.TryPress(reset.Collider), Is.True);
            Assert.That(s.Tray.IsShown, Is.True);
            Assert.That(s.Tray.IsPinned, Is.True);
        }

        [Test]
        public void Pinned_palm_dock_sits_nearer_than_the_hand_plane() =>
            Assert.That(PalmTray.PinnedOffset.z, Is.LessThan(SpreadWorkspace.HandDistance - .03f));

        [Test]
        public void Lost_hand_for_under_the_grace_keeps_the_dock_shown()
        {
            var s = Build();
            ShowForPalm(s);
            Step(s, PalmTray.PalmState.Unknown, default, 10f);
            Step(s, PalmTray.PalmState.Unknown, default, 10f + PalmTray.LostHandGraceSeconds - .1f);
            Assert.That(s.Tray.IsShown, Is.True);
        }

        [Test]
        public void Lost_hand_for_the_grace_hides_the_dock()
        {
            var s = Build();
            ShowForPalm(s);
            Step(s, PalmTray.PalmState.Unknown, default, 10f);
            Step(s, PalmTray.PalmState.Unknown, default, 10f + PalmTray.LostHandGraceSeconds);
            Assert.That(s.Tray.IsShown, Is.False);
        }

        [Test]
        public void Unknown_never_shows_the_dock()
        {
            var s = Build();
            Step(s, PalmTray.PalmState.Unknown, default, 0f);
            Step(s, PalmTray.PalmState.Unknown, default, 1f);
            Assert.That(s.Tray.IsShown, Is.False);
        }

        [Test]
        public void Palm_away_for_the_hide_delay_hides_the_dock()
        {
            var s = Build();
            ShowForPalm(s);
            Step(s, PalmTray.PalmState.Away, default, 10f);
            Step(s, PalmTray.PalmState.Away, default, 10f + PalmTray.HideAfterSeconds - .1f);
            Assert.That(s.Tray.IsShown, Is.True);
            Step(s, PalmTray.PalmState.Away, default, 10f + PalmTray.HideAfterSeconds);
            Assert.That(s.Tray.IsShown, Is.False);
        }

        [Test]
        public void Engaged_dock_neither_hides_nor_moves()
        {
            var s = Build();
            ShowForPalm(s);
            var p = new Vector3(.1f, 1.0f, .4f);
            Step(s, PalmTray.PalmState.Up, p, 10f);
            var at = s.Tray.TrayRoot.position;
            SetEngaged(s, () => true);
            Step(s, PalmTray.PalmState.Away, p, 11f);
            Step(s, PalmTray.PalmState.Away, p, 20f);
            Step(s, PalmTray.PalmState.Unknown, p, 21f);
            Step(s, PalmTray.PalmState.Unknown, p, 30f);
            Step(s, PalmTray.PalmState.Up, p + new Vector3(.3f, 0f, 0f), 31f);
            Assert.That(s.Tray.IsShown, Is.True);
            Assert.That((s.Tray.TrayRoot.position - at).magnitude, Is.LessThan(1e-6f));
        }
    }
}
