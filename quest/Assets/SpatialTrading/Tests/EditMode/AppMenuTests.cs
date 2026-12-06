using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using SpatialTrading.Components;
using SpatialTrading.Domain;
using SpatialTrading.Market;
using SpatialTrading.Spread;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SpatialTrading.Tests
{
    /// <summary>
    /// Unity-only (GameObjects, uGUI): run by the Unity test runner, excluded from tests/Domain/Domain.Tests.csproj.
    /// </summary>
    public sealed class AppMenuTests
    {
        private readonly List<Object> _made = new List<Object>();
        private string _token, _url;
        private Action _quit;

        [SetUp]
        public void SetUp()
        {
            // No gateway settings: nothing here may reach the network.
            _token = Environment.GetEnvironmentVariable(MarketDataSession.EditorTokenVariable);
            _url = Environment.GetEnvironmentVariable(MarketDataSession.EditorUrlVariable);
            Environment.SetEnvironmentVariable(MarketDataSession.EditorTokenVariable, "test-only");
            Environment.SetEnvironmentVariable(MarketDataSession.EditorUrlVariable, null);
            _quit = AppQuit.Quit;
        }

        [TearDown]
        public void TearDown()
        {
            AppQuit.Quit = _quit;
            Environment.SetEnvironmentVariable(MarketDataSession.EditorTokenVariable, _token);
            Environment.SetEnvironmentVariable(MarketDataSession.EditorUrlVariable, _url);
            foreach (var o in _made) if (o != null) Object.DestroyImmediate(o);
            _made.Clear();
        }

        private sealed class Spread
        {
            public SpreadWorkspace Workspace;
            public SpreadDock Dock;
            public AppMenu Menu;
            public Transform Head;
            public SpreadPanel Panel;
            public GameObject[] Interactors;
        }

        private GameObject Make(string name, params Type[] components)
        {
            var go = new GameObject(name, components);
            _made.Add(go);
            return go;
        }

        /// <summary>A workspace with one panel (관심종목), the dock and the menu, started (Awake, Start) unless asked not to.</summary>
        private Spread Build(MarketDataSession market = null, bool start = true)
        {
            var head = Make("Head").transform;
            head.SetPositionAndRotation(new Vector3(.3f, 1.5f, -.2f), Quaternion.Euler(0f, 20f, 0f));
            var workspace = Make("Spread").AddComponent<SpreadWorkspace>();

            var panelRoot = Make("Panel " + PanelId.Watchlist);
            var content = new GameObject("Watchlist content", typeof(RectTransform));
            content.transform.SetParent(panelRoot.transform, false);
            var watchlist = content.AddComponent<WatchlistPanel>();
            var panel = panelRoot.AddComponent<SpreadPanel>();
            Set(panel, "_id", PanelId.Watchlist);
            Set(panel, "_workspace", workspace);
            Set(panel, "_content", watchlist);
            var fade = new GameObject("Watchlist fade", typeof(RectTransform), typeof(CanvasGroup));
            fade.transform.SetParent(panelRoot.transform, false);
            Set(panel, "_fade", fade.GetComponent<CanvasGroup>());
            var handleFade = new GameObject("Watchlist handle fade", typeof(RectTransform), typeof(CanvasGroup));
            handleFade.transform.SetParent(panelRoot.transform, false);
            Set(panel, "_handleFade", handleFade.GetComponent<CanvasGroup>());

            var dockRoot = Make("Dock");
            var surface = new GameObject("Dock surface", typeof(RectTransform), typeof(Canvas));
            surface.transform.SetParent(dockRoot.transform, false);
            surface.transform.localScale = Vector3.one * .001f;
            var dock = dockRoot.AddComponent<SpreadDock>();
            dock.Configure(workspace, (RectTransform)surface.transform);

            var menu = Make("App Menu").AddComponent<AppMenu>();
            menu.Configure(null);

            var interactors = new[] { Make("Poke interactor"), Make("Ray interactor"), Make("Grab interactor") };

            workspace.Configure(head, null, market, null, new[] { panel }, dock, menu, interactors);
            Invoke(workspace, "Awake");
            Invoke(dock, "Awake");
            if (start) Invoke(workspace, "Start");
            return new Spread { Workspace = workspace, Dock = dock, Menu = menu, Head = head, Panel = panel, Interactors = interactors };
        }

        private static void Set(object target, string field, object value) =>
            target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

        private static object Get(object target, string field) =>
            target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);

        private static void Invoke(object target, string method) =>
            target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, null);

        private static void Invoke(object target, string method, params object[] args) =>
            target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);

        [Test]
        public void Dock_has_menu_entry_last_and_always_shown()
        {
            var s = Build();
            var entries = s.Dock.Entries;
            var menu = entries.Last();
            Assert.That(menu.Kind, Is.EqualTo(SpreadDock.EntryKind.Menu));
            Assert.That(entries[entries.Length - 2].Kind, Is.EqualTo(SpreadDock.EntryKind.Reset));
            Assert.That(entries.Count(e => e.Kind == SpreadDock.EntryKind.Menu), Is.EqualTo(1));
            Assert.That(menu.Rect.sizeDelta.x, Is.EqualTo(SpreadDock.ButtonMm));
            Assert.That(s.Dock.MenuButtonRect, Is.SameAs(menu.Rect));
            var label = menu.Rect.GetComponentInChildren<TMPro.TMP_Text>(true).text;
            Assert.That(label, Is.EqualTo("메뉴").Or.EqualTo("⚙"));

            // Nothing dismissed: only 기본 배치로 and the menu button show, the menu button last.
            s.Dock.Refresh();
            Assert.That(menu.Button.gameObject.activeSelf, Is.True);
            Assert.That(menu.Collider.gameObject.activeSelf, Is.True);
            Assert.That(s.Dock.Canvas.sizeDelta.x, Is.EqualTo(SpreadLayout.DockWidthMm(0)));
            var reset = entries.First(e => e.Kind == SpreadDock.EntryKind.Reset);
            Assert.That(menu.Rect.anchoredPosition.x, Is.GreaterThan(reset.Rect.anchoredPosition.x));
            var right = menu.Rect.anchoredPosition.x + menu.Rect.sizeDelta.x * .5f;
            Assert.That(right, Is.EqualTo(SpreadLayout.DockWidthMm(0) - SpreadDock.PadMm).Within(.01f));

            // One dismissed: still shown, still last, the dock one button wider.
            s.Workspace.Layout.Dismiss(PanelId.Watchlist);
            s.Dock.Refresh();
            Assert.That(menu.Button.gameObject.activeSelf, Is.True);
            Assert.That(s.Dock.Canvas.sizeDelta.x, Is.EqualTo(SpreadLayout.DockWidthMm(1)));
            var shown = entries.Where(e => e.Button.gameObject.activeSelf).ToArray();
            Assert.That(shown.Last(), Is.SameAs(menu));
            Assert.That(shown.All(e => e == menu || e.Rect.anchoredPosition.x < menu.Rect.anchoredPosition.x), Is.True);
        }

        [Test]
        public void Dock_menu_button_toggles_menu()
        {
            var s = Build();
            Assert.That(s.Workspace.MenuOpen, Is.False);
            s.Dock.Entries.Last().Button.onClick.Invoke();
            Assert.That(s.Workspace.MenuOpen, Is.True);
            Assert.That(s.Menu.IsOpen, Is.True);
        }

        [Test]
        public void Menu_toggle_opens_and_closes()
        {
            var s = Build();
            Assert.That(s.Menu.IsOpen, Is.False, "starts closed");
            s.Workspace.ToggleMenu();
            Assert.That(s.Workspace.MenuOpen, Is.True);
            s.Workspace.ToggleMenu();
            Assert.That(s.Workspace.MenuOpen, Is.False);
            s.Workspace.OpenMenu();
            s.Workspace.OpenMenu();
            Assert.That(s.Workspace.MenuOpen, Is.True);
            s.Workspace.CloseMenu();
            Assert.That(s.Workspace.MenuOpen, Is.False);
        }

        [Test]
        public void Dock_sits_on_the_hand_plane_left_of_the_order_panel()
        {
            var s = Build();
            var local = Quaternion.Inverse(s.Workspace.Rotation) * (s.Dock.transform.position - s.Workspace.Origin);
            Assert.That((local - SpreadDock.LocalTopRight).magnitude, Is.LessThan(1e-4f));
            Assert.That(s.Dock.transform.localScale.x, Is.EqualTo(SpreadLayout.HandScale).Within(1e-6f));
            var order = SpreadLayout.TraderDefault()[PanelId.Order];
            Assert.That(SpreadDock.LocalTopRight.x, Is.EqualTo(order.X * SpreadLayout.HandCellMeters - .02f).Within(1e-5f));
            Assert.That(SpreadDock.LocalTopRight.y - SpreadDock.HeightMm * SpreadLayout.HandScale * .001f,
                Is.EqualTo(order.Y * SpreadLayout.HandCellMeters + SpreadWorkspace.HandHeight).Within(1e-5f), "bottoms line up");
            Assert.That(SpreadDock.LocalTopRight.z, Is.EqualTo(SpreadWorkspace.HandDistance));
        }

        [Test]
        public void Dock_grows_left_with_menu_and_reset_pinned()
        {
            var s = Build();
            s.Dock.Refresh();
            var menu = s.Dock.Entries.Last();
            var reset = s.Dock.Entries.First(e => e.Kind == SpreadDock.EntryKind.Reset);
            var corners = new Vector3[4];
            menu.Rect.GetWorldCorners(corners); var menuBefore = corners[2];
            reset.Rect.GetWorldCorners(corners); var resetBefore = corners[2];
            s.Dock.Canvas.GetWorldCorners(corners); var dockRightBefore = corners[2];
            foreach (PanelId id in System.Enum.GetValues(typeof(PanelId))) if (SpreadLayout.Docked(id)) s.Workspace.Layout.Dismiss(id);
            s.Dock.Refresh();
            menu.Rect.GetWorldCorners(corners); Assert.That((corners[2] - menuBefore).magnitude, Is.LessThan(1e-5f));
            reset.Rect.GetWorldCorners(corners); Assert.That((corners[2] - resetBefore).magnitude, Is.LessThan(1e-5f));
            s.Dock.Canvas.GetWorldCorners(corners);
            Assert.That((corners[2] - dockRightBefore).magnitude, Is.LessThan(1e-5f), "right edge pinned");
            Assert.That(s.Dock.Canvas.sizeDelta.x, Is.EqualTo(SpreadLayout.DockWidthMm(6)));
        }

        [Test]
        public void Dock_colliders_sit_on_their_buttons()
        {
            var s = Build();
            s.Workspace.Layout.Dismiss(PanelId.Watchlist);
            s.Dock.Refresh();
            var corners = new Vector3[4];
            foreach (var e in s.Dock.Entries.Where(e => e.Button.gameObject.activeSelf))
            {
                e.Rect.GetWorldCorners(corners);
                var centre = (corners[0] + corners[2]) * .5f;
                Assert.That((e.Collider.bounds.center - centre).magnitude, Is.LessThan(1e-4f), e.Rect.name);
            }
        }

        [Test]
        public void Menu_sits_above_the_menu_button_nearer_than_the_panels()
        {
            var s = Build();
            s.Workspace.OpenMenu();
            var corners = new Vector3[4];
            s.Dock.MenuButtonRect.GetWorldCorners(corners);
            var buttonTopRight = corners[2];
            var card = s.Menu.Canvas;
            card.GetWorldCorners(corners);
            var cardBottomRight = corners[3];
            var rot = s.Workspace.Rotation;
            var d = Quaternion.Inverse(rot) * (cardBottomRight - buttonTopRight);
            Assert.That(d.x, Is.EqualTo(0f).Within(1e-4f), "right edges line up");
            Assert.That(d.y, Is.GreaterThan(0f).And.LessThan(.02f), "just above the button");
            Assert.That(d.z, Is.EqualTo(-AppMenu.NearerMm * .001f).Within(1e-4f), "nearer the viewer than the dock");
            Assert.That(s.Menu.transform.lossyScale.x, Is.EqualTo(AppMenu.Scale).Within(1e-6f));
            Assert.That(card.rect.width, Is.EqualTo(AppMenu.WidthMm));
            Assert.That(card.rect.height, Is.EqualTo(AppMenu.HeightMm));
            Assert.That(Quaternion.Angle(s.Menu.Canvas.rotation, rot), Is.LessThan(.01f));

            // Recenter carries the menu with the dock.
            s.Head.SetPositionAndRotation(new Vector3(-1f, 1.6f, 2f), Quaternion.Euler(0f, -70f, 0f));
            s.Workspace.Recenter();
            s.Dock.MenuButtonRect.GetWorldCorners(corners);
            buttonTopRight = corners[2];
            card.GetWorldCorners(corners);
            d = Quaternion.Inverse(s.Workspace.Rotation) * (corners[3] - buttonTopRight);
            Assert.That(d.x, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(d.z, Is.EqualTo(-AppMenu.NearerMm * .001f).Within(1e-4f));
        }

        // ---------- movable menu ----------

        private sealed class Grab { public GameObject[] Parts; }

        private Grab GrabStandIn(Spread s)
        {
            var parts = new[] { Make("Menu grab body"), Make("Menu grab strip") };
            foreach (var part in parts) part.transform.SetParent(s.Menu.transform, false); // children of the root, as generated
            var body = parts[0].AddComponent<BoxCollider>();
            var strip = parts[1].AddComponent<BoxCollider>();
            s.Menu.ConfigureGrab(null, body, strip, parts, null);
            return new Grab { Parts = parts };
        }

        [Test]
        public void Menu_hints_have_exact_copy()
        {
            Assert.That(AppMenu.QuitHintText, Is.EqualTo("종료 후 Meta 버튼으로 홈 메뉴"));
            Assert.That(AppMenu.SystemHintText, Is.EqualTo("홈 · 시스템 메뉴: Meta 버튼 (또는 오른손 손바닥 핀치)"));
            var s = Build();
            var texts = s.Menu.Canvas.GetComponentsInChildren<TMPro.TMP_Text>(true);
            var quitHint = texts.Single(t => t.text == AppMenu.QuitHintText);
            var systemHint = texts.Single(t => t.text == AppMenu.SystemHintText);
            Assert.That(quitHint.GetComponentInParent<Button>(), Is.Null);
            Assert.That(systemHint.GetComponentInParent<Button>(), Is.Null);

            var quit = s.Menu.QuitButton.GetComponent<RectTransform>();
            var q = (RectTransform)quitHint.transform;
            var card = s.Menu.Canvas;
            Assert.That(q.localPosition.x - q.pivot.x * q.rect.width, Is.GreaterThan(quit.localPosition.x + quit.rect.width * .5f - 1f), "right of 앱 종료");
            Assert.That(q.localPosition.y + (1f - q.pivot.y) * q.rect.height, Is.EqualTo(quit.localPosition.y + (1f - quit.pivot.y) * quit.rect.height).Within(1f), "same row (top edges)");
            var h = (RectTransform)systemHint.transform;
            var bottom = h.localPosition.y - h.pivot.y * h.rect.height;
            Assert.That(bottom, Is.GreaterThanOrEqualTo(-card.pivot.y * card.rect.height - .01f), "inside the card");
            Assert.That(h.localPosition.y + (1f - h.pivot.y) * h.rect.height, Is.LessThanOrEqualTo((1f - card.pivot.y) * card.rect.height + .01f));
        }

        [Test]
        public void Menu_reopens_where_it_was_dropped()
        {
            var s = Build();
            s.Workspace.OpenMenu();
            var start = s.Menu.transform.position;
            Assert.That(s.Menu.BeginMove(), Is.True);
            s.Menu.transform.position = start + s.Workspace.Rotation * new Vector3(.3f, 0f, 0f);
            s.Menu.EndMove();
            var dropped = s.Menu.transform.position; // the pose the drop settled on
            var droppedCentre = CardCentre(s);
            Assert.That(s.Workspace.MenuMoved, Is.True);
            Assert.That(s.Menu.IsMoving, Is.False);
            s.Workspace.CloseMenu();
            s.Workspace.OpenMenu();
            Assert.That(Vector3.Distance(s.Menu.transform.position, dropped), Is.LessThan(1e-4f));
            Assert.That(Vector3.Distance(CardCentre(s), droppedCentre), Is.LessThan(1e-4f));
            var h = s.Head.position;
            var yaw = FreePlacement.FacingYawDeg(h.x, h.z, droppedCentre.x, droppedCentre.z, 0f);
            Assert.That(Mathf.DeltaAngle(s.Menu.transform.eulerAngles.y, yaw), Is.EqualTo(0f).Within(.01f), "faces the head from the card centre");
        }

        [Test]
        public void Menu_still_release_keeps_pose()
        {
            var s = Build();
            s.Workspace.OpenMenu();
            var start = s.Menu.transform.position;
            var raised = 0;
            s.Menu.MoveEnded += _ => raised++;
            Assert.That(s.Menu.BeginMove(), Is.True);
            s.Menu.transform.position = start + Vector3.up * .01f;
            s.Menu.EndMove();
            Assert.That(raised, Is.EqualTo(0));
            Assert.That(s.Workspace.MenuMoved, Is.False);
            Assert.That(Vector3.Distance(s.Menu.transform.position, start), Is.LessThan(1e-4f), "back above the 메뉴 button");
        }

        /// <summary>The card's centre in world space (the root origin is its bottom-right corner).</summary>
        private static Vector3 CardCentre(Spread s)
        {
            var card = s.Menu.Canvas;
            return card.TransformPoint(card.rect.center);
        }

        /// <summary>Lets go of the card with its centre at <paramref name="centre"/> (the pose it was held in).</summary>
        private static void DropCentreAt(Spread s, Vector3 centre)
        {
            s.Workspace.OpenMenu();
            var t = s.Menu.transform;
            var corner = centre - t.rotation * new Vector3(-AppMenu.WidthMm * .5f, AppMenu.HeightMm * .5f, 0f) * (.001f * t.lossyScale.x);
            s.Workspace.DropMenu(corner);
        }

        private void DropAt(Spread s, float meters)
        {
            var h = s.Head.position;
            DropCentreAt(s, new Vector3(h.x, 1.2f, h.z + meters));
        }

        private static float Flat(Vector3 a, Vector3 b) => Mathf.Sqrt((a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z));

        [Test]
        public void Menu_drop_follows_panel_distance_and_scale_rules()
        {
            var s = Build();
            DropAt(s, .2f);
            var h = s.Head.position;
            Assert.That(Flat(CardCentre(s), h), Is.EqualTo(.40f).Within(1e-3f), "the centre is clamped, not the corner");
            Assert.That(s.Menu.transform.lossyScale.x, Is.EqualTo(.7f).Within(1e-5f));
            DropAt(s, 1.2f);
            Assert.That(s.Menu.transform.lossyScale.x, Is.EqualTo(1f).Within(1e-5f));
            DropAt(s, 5f);
            Assert.That(Flat(CardCentre(s), h), Is.EqualTo(3f).Within(1e-3f));
        }

        [Test]
        public void Menu_drop_places_the_card_from_its_centre()
        {
            var s = Build();
            var h = s.Head.position;
            var centre = new Vector3(h.x, 1.2f, h.z + .45f); // inside the clamp, on the 0.7 plane
            DropCentreAt(s, centre);
            Assert.That(Vector3.Distance(CardCentre(s), centre), Is.LessThan(1e-3f), "the centre stays where it was dropped");
            var yaw = FreePlacement.FacingYawDeg(h.x, h.z, centre.x, centre.z, 0f);
            Assert.That(Mathf.DeltaAngle(s.Menu.transform.eulerAngles.y, yaw), Is.EqualTo(0f).Within(.01f), "faces the head from its centre");
            var tilt = FreePlacement.TiltDeg(h.y, centre.y, Flat(centre, h));
            Assert.That(Mathf.DeltaAngle(s.Menu.transform.eulerAngles.x, tilt), Is.EqualTo(0f).Within(.01f), "tilted from its centre");
        }

        [Test]
        public void Menu_scale_change_keeps_the_centre_fixed()
        {
            var s = Build();
            var h = s.Head.position;
            var near = new Vector3(h.x, 1.2f, h.z + .7f); // 0.7 plane
            DropCentreAt(s, near);
            Assert.That(s.Menu.transform.lossyScale.x, Is.EqualTo(.7f).Within(1e-5f));
            var far = new Vector3(h.x, 1.2f, h.z + 1.0f); // across 0.775 m: 1.0 plane
            DropCentreAt(s, far);
            Assert.That(s.Menu.transform.lossyScale.x, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(Vector3.Distance(CardCentre(s), far), Is.LessThan(1e-3f), "scaled about the centre, not the corner");
        }

        [Test]
        public void Menu_sorts_over_the_dock_by_default_and_like_a_panel_once_moved()
        {
            var s = Build();
            var canvas = s.Menu.Canvas.GetComponent<Canvas>();
            s.Workspace.OpenMenu();
            Assert.That(canvas.sortingOrder, Is.EqualTo(20), "default seat: over the dock");
            DropAt(s, 1.2f);
            Assert.That(canvas.sortingOrder, Is.EqualTo(0), "dropped: a panel's base order, so a nearer panel draws over it");
            s.Workspace.Reset();
            s.Workspace.OpenMenu();
            Assert.That(canvas.sortingOrder, Is.EqualTo(20), "reset: back over the dock");
        }

        [Test]
        public void Menu_grab_strip_overhang_follows_the_scale()
        {
            var s = Build();
            GrabStandIn(s);
            var strip = (BoxCollider)Get(s.Menu, "_grabStrip");
            s.Workspace.OpenMenu();
            Assert.That(strip.size.y, Is.EqualTo((HoloStyle.GrabStripDepthMm + HoloStyle.GrabStripOverhangFor(.7f)) * .001f).Within(1e-5f));
            DropAt(s, 1.2f); // 1.0 plane
            Assert.That(strip.size.y, Is.EqualTo((HoloStyle.GrabStripDepthMm + HoloStyle.GrabStripOverhangFor(1f)) * .001f).Within(1e-5f));
        }

        [Test]
        public void Mouse_ray_reaches_buttons_and_the_card_through_the_grab_volumes()
        {
            var s = Build();
            var grab = GrabStandIn(s);
            s.Menu.gameObject.AddComponent<Rigidbody>().isKinematic = true;
            s.Workspace.OpenMenu();
            Physics.SyncTransforms();
            var card = s.Menu.Canvas;
            var forward = card.forward;
            RaycastHit From(Vector3 canvasPoint)
            {
                var at = card.TransformPoint(canvasPoint);
                Assert.That(Physics.Raycast(at - forward * .3f, forward, out var hit, 1f), Is.True);
                return hit;
            }

            var button = (RectTransform)s.Menu.QuitButton.transform;
            var centre = card.InverseTransformPoint(button.TransformPoint(button.rect.center));
            var onButton = From(centre);
            Assert.That(s.Menu.IsCardBody(onButton.collider), Is.False, "the button's collider is the nearer hit, not the grab body");
            var quits = 0;
            AppQuit.Quit = () => quits++;
            Assert.That(s.Menu.TryPress(onButton.collider), Is.True);
            Assert.That(quits, Is.EqualTo(1));

            var onCard = From(new Vector3(-AppMenu.WidthMm * .5f, 12f, 0f)); // the bottom margin, no button there
            Assert.That(s.Menu.IsCardBody(onCard.collider), Is.True, "a press on the card background starts a move");
            Assert.That(onCard.collider.gameObject, Is.SameAs(grab.Parts[0]));

            var onTitle = From(new Vector3(-AppMenu.WidthMm * .5f, AppMenu.HeightMm - 6f, 0f));
            Assert.That(s.Menu.IsCardBody(onTitle.collider), Is.True, "the title strip moves it too");
        }

        [Test]
        public void Menu_reset_returns_above_the_dock_and_recenter_carries_it()
        {
            var s = Build();
            DropAt(s, 1.2f);
            var before = Quaternion.Inverse(s.Workspace.Rotation) * (s.Menu.transform.position - s.Workspace.Origin);
            var beforeYaw = Mathf.DeltaAngle(s.Workspace.Rotation.eulerAngles.y, s.Menu.transform.eulerAngles.y);
            s.Head.SetPositionAndRotation(new Vector3(-1f, 1.6f, 2f), Quaternion.Euler(0f, -70f, 0f));
            s.Workspace.Recenter();
            var after = Quaternion.Inverse(s.Workspace.Rotation) * (s.Menu.transform.position - s.Workspace.Origin);
            Assert.That(Vector3.Distance(before, after), Is.LessThan(1e-4f));
            Assert.That(Mathf.DeltaAngle(s.Workspace.Rotation.eulerAngles.y, s.Menu.transform.eulerAngles.y), Is.EqualTo(beforeYaw).Within(.01f));

            s.Workspace.Reset();
            Assert.That(s.Workspace.MenuMoved, Is.False);
            var corners = new Vector3[4];
            s.Dock.MenuButtonRect.GetWorldCorners(corners);
            var buttonTopRight = corners[2];
            s.Menu.Canvas.GetWorldCorners(corners);
            var d = Quaternion.Inverse(s.Workspace.Rotation) * (corners[3] - buttonTopRight);
            Assert.That(d.x, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(d.y, Is.GreaterThan(0f).And.LessThan(.02f));
            Assert.That(d.z, Is.EqualTo(-AppMenu.NearerMm * .001f).Within(1e-4f));
            Assert.That(s.Menu.transform.lossyScale.x, Is.EqualTo(AppMenu.Scale).Within(1e-6f));
        }

        [Test]
        public void Closed_menu_has_no_live_grab()
        {
            var s = Build();
            var grab = GrabStandIn(s);
            Assert.That(grab.Parts.All(p => !p.activeSelf), Is.True, "closed");
            s.Workspace.OpenMenu();
            Assert.That(grab.Parts.All(p => p.activeSelf), Is.True, "open");
            s.Workspace.CloseMenu();
            Assert.That(grab.Parts.All(p => !p.activeSelf), Is.True, "closed again");
        }

        [Test]
        public void Focus_lost_ends_a_menu_grab()
        {
            var s = Build();
            s.Workspace.OpenMenu();
            var raised = 0;
            s.Menu.MoveEnded += _ => raised++;
            Assert.That(s.Menu.BeginMove(), Is.True);
            s.Workspace.SetInputFocus(false);
            Assert.That(s.Menu.IsMoving, Is.False);
            Assert.That(raised, Is.EqualTo(0));
            Assert.That(s.Workspace.MenuOpen, Is.True);
        }

        [Test]
        public void Menu_action_closes_menu()
        {
            var s = Build();
            var ws = s.Workspace;
            ws.Layout.Dismiss(PanelId.Watchlist);
            ws.OpenMenu();
            s.Menu.ResetButton.onClick.Invoke();
            Assert.That(ws.MenuOpen, Is.False);
            Assert.That(ws.Layout.IsDismissed(PanelId.Watchlist), Is.False, "기본 배치로 ran");

            ws.OpenMenu();
            s.Head.SetPositionAndRotation(new Vector3(2f, 1.4f, 1f), Quaternion.Euler(0f, 90f, 0f));
            s.Menu.RecenterButton.onClick.Invoke();
            Assert.That(ws.MenuOpen, Is.False);
            Assert.That((ws.Origin - s.Head.position).magnitude, Is.LessThan(1e-4f), "정면으로 ran");
        }

        [Test]
        public void Quit_calls_AppQuit()
        {
            var s = Build();
            var quits = 0;
            AppQuit.Quit = () => quits++;
            s.Workspace.OpenMenu();
            s.Menu.QuitButton.onClick.Invoke();
            Assert.That(quits, Is.EqualTo(1));
        }

        [Test]
        public void Open_menu_ages_heartbeat_without_Changed()
        {
            var market = Make("Market").AddComponent<MarketDataSession>();
            // A live stream whose last heartbeat was 14 s ago (set directly: no gateway, no Update, no Changed).
            ((List<string>)Get(market, "_codes")).Add(TraderCatalog.Charts[0].Code);
            Set(market, "_heartbeatSeen", true);
            Set(market, "_heartbeatAt", (float?)(Time.unscaledTime - 14.2f));
            var changed = 0;
            market.Changed += () => changed++;
            var s = Build(market, start: false);

            s.Workspace.OpenMenu();
            Assert.That(s.Menu.GatewayText, Is.EqualTo(MenuStatus.GatewayUp));
            Assert.That(s.Menu.KiwoomText, Is.EqualTo("키움 연결됨 · 14초 전"));

            Set(market, "_heartbeatAt", (float?)(Time.unscaledTime - 16.2f));
            Invoke(s.Workspace, "Tick"); // the once-a-second refresh
            Assert.That(s.Menu.GatewayText, Is.EqualTo(MenuStatus.GatewayDown));
            Assert.That(s.Menu.KiwoomText, Is.EqualTo(MenuStatus.KiwoomUnknown));
            Assert.That(changed, Is.EqualTo(0), "no Changed was raised");
        }

        [Test]
        public void Link_before_first_heartbeat_has_no_age()
        {
            var market = Make("Market").AddComponent<MarketDataSession>();
            ((List<string>)Get(market, "_codes")).Add(TraderCatalog.Charts[0].Code);
            Set(market, "_heartbeatAt", (float?)Time.unscaledTime); // the subscription's window, not a heartbeat
            var link = market.Link;
            Assert.That(link.Streaming, Is.True);
            Assert.That(link.HeartbeatAgeSeconds, Is.Null);
            Assert.That(MenuStatus.Gateway(link).text, Is.EqualTo(MenuStatus.GatewayConnecting));
        }

        [Test]
        public void Menu_buttons_are_at_least_55mm()
        {
            var s = Build();
            s.Workspace.OpenMenu();
            var buttons = s.Menu.Canvas.GetComponentsInChildren<Button>(true);
            Assert.That(buttons.Length, Is.EqualTo(3));
            foreach (var b in buttons)
            {
                var size = ((RectTransform)b.transform).rect.size;
                Assert.That(size.x, Is.GreaterThanOrEqualTo(55f), b.name);
                Assert.That(size.y, Is.GreaterThanOrEqualTo(55f), b.name);
            }
            var labels = buttons.Select(b => b.GetComponentInChildren<TMPro.TMP_Text>(true).text).ToArray();
            Assert.That(labels, Is.EquivalentTo(new[] { "정면으로", "기본 배치로", "앱 종료" }));
            var gear = s.Dock.MenuButtonRect.rect.size;
            Assert.That(gear.x, Is.GreaterThanOrEqualTo(55f));
            Assert.That(gear.y, Is.GreaterThanOrEqualTo(55f));
        }

        [Test]
        public void Mouse_reaches_menu_buttons_through_their_colliders()
        {
            var s = Build();
            s.Workspace.OpenMenu();
            var quits = 0;
            AppQuit.Quit = () => quits++;
            var collider = s.Menu.QuitButton.GetComponentInChildren<BoxCollider>(true);
            Assert.That(collider, Is.Not.Null);
            Assert.That(s.Menu.TryPress(collider), Is.True);
            Assert.That(quits, Is.EqualTo(1));
            Assert.That(s.Menu.TryPress(s.Dock.Entries.Last().Collider), Is.False, "not one of the menu's");

            s.Workspace.CloseMenu();
            Assert.That(collider.gameObject.activeInHierarchy, Is.False, "a closed menu takes no presses");
            Assert.That(s.Menu.TryPress(collider), Is.False);
        }

        [Test]
        public void SetDim_fades_the_card()
        {
            var s = Build();
            s.Menu.SetDim(.35f);
            Assert.That(s.Menu.Canvas.GetComponent<CanvasGroup>().alpha, Is.EqualTo(.35f).Within(1e-5f));
            s.Menu.SetDim(1f);
            Assert.That(s.Menu.Canvas.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1f).Within(1e-5f));
        }

        private static float PanelAlpha(SpreadPanel panel) => ((CanvasGroup)Get(panel, "_fade")).alpha;
        private static float HandleAlpha(SpreadPanel panel) => ((CanvasGroup)Get(panel, "_handleFade")).alpha;
        private static float DockAlpha(SpreadDock dock) => dock.Canvas.GetComponent<CanvasGroup>().alpha;
        private static float MenuAlpha(AppMenu menu) => menu.Canvas.GetComponent<CanvasGroup>().alpha;

        [Test]
        public void Focus_lost_dims_and_disables_interactors()
        {
            var s = Build();
            Assert.That(s.Workspace.HasInputFocus, Is.True, "starts focused");
            s.Workspace.SetInputFocus(false);
            Assert.That(s.Workspace.HasInputFocus, Is.False);
            Assert.That(PanelAlpha(s.Panel), Is.EqualTo(.35f).Within(1e-5f));
            Assert.That(HandleAlpha(s.Panel), Is.EqualTo(.35f).Within(1e-5f));
            Assert.That(DockAlpha(s.Dock), Is.EqualTo(.35f).Within(1e-5f));
            Assert.That(MenuAlpha(s.Menu), Is.EqualTo(.35f).Within(1e-5f));
            Assert.That(s.Interactors.All(i => !i.activeSelf), Is.True, "poke, ray and grab interactors are off");
        }

        [Test]
        public void Focus_regained_restores_everything()
        {
            var s = Build();
            s.Workspace.OpenMenu();
            var before = s.Panel.transform.position;
            var rect = s.Workspace.Layout[PanelId.Watchlist];
            s.Workspace.SetInputFocus(false);
            s.Workspace.SetInputFocus(true);
            Assert.That(s.Workspace.HasInputFocus, Is.True);
            Assert.That(PanelAlpha(s.Panel), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(HandleAlpha(s.Panel), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(DockAlpha(s.Dock), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(MenuAlpha(s.Menu), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(s.Interactors.All(i => i.activeSelf), Is.True);
            Assert.That(s.Workspace.MenuOpen, Is.True, "menu open/closed state unchanged");
            Assert.That(s.Workspace.Layout[PanelId.Watchlist], Is.EqualTo(rect), "layout unchanged");
            Assert.That((s.Panel.transform.position - before).magnitude, Is.LessThan(1e-5f));
        }

        [Test]
        public void Focus_regained_leaves_an_interactor_that_was_already_off_alone()
        {
            var s = Build();
            s.Interactors[1].SetActive(false); // e.g. the rig's own state turned it off
            s.Workspace.SetInputFocus(false);
            s.Workspace.SetInputFocus(true);
            Assert.That(s.Interactors[0].activeSelf, Is.True);
            Assert.That(s.Interactors[1].activeSelf, Is.False);
            Assert.That(s.Interactors[2].activeSelf, Is.True);
        }

        [Test]
        public void Focus_lost_mid_move_settles_panel()
        {
            var s = Build();
            Assert.That(s.Panel.BeginMove(), Is.True);
            Assert.That(s.Panel.IsHeld, Is.True);
            s.Panel.transform.position += s.Workspace.Rotation * new Vector3(.2f, .05f, 0f); // the hand carried it off the grid
            s.Workspace.SetInputFocus(false);
            Assert.That(s.Panel.IsHeld, Is.False, "the move ended");
            Assert.That(s.Workspace.IsFloating(PanelId.Watchlist), Is.True, "dropped where it was, as on release");
            Assert.That(s.Workspace.Layout.IsDismissed(PanelId.Watchlist), Is.False, "never a flick");

            // A resize in progress ends too.
            s.Workspace.SetInputFocus(true);
            Assert.That(s.Panel.BeginResize(), Is.True);
            s.Workspace.SetInputFocus(false);
            Assert.That(s.Panel.IsHeld, Is.False);
        }

        [Test]
        public void Dim_multiplies_into_the_panel_fade()
        {
            var s = Build();
            s.Workspace.SetInputFocus(false);
            s.Panel.Settle(); // a flourish ending while dimmed sets full alpha through SetAlpha
            Assert.That(PanelAlpha(s.Panel), Is.EqualTo(.35f).Within(1e-5f));
            s.Workspace.SetInputFocus(true);
            Assert.That(PanelAlpha(s.Panel), Is.EqualTo(1f).Within(1e-5f));
        }

        /// <summary>A focus guard on the workspace whose XR source reports <paramref name="xr"/> (null: no XR device).</summary>
        private static FocusGuard Guard(Spread s, Func<bool?> xr)
        {
            var guard = s.Workspace.gameObject.AddComponent<FocusGuard>();
            guard.Configure(s.Workspace);
            typeof(FocusGuard).GetField("XrFocus", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(guard, xr);
            return guard;
        }

        [Test]
        public void Window_focus_is_ignored_while_XR_reports_input_focus()
        {
            var s = Build();
            var guard = Guard(s, () => true);
            Invoke(guard, "Update");
            Invoke(guard, "OnApplicationFocus", false); // e.g. the simulator window or a capture tool took the desktop focus
            Assert.That(s.Workspace.HasInputFocus, Is.True);
            Assert.That(PanelAlpha(s.Panel), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(s.Interactors.All(i => i.activeSelf), Is.True);
        }

        [Test]
        public void XR_input_focus_is_polled_each_frame()
        {
            var s = Build();
            bool? xr = false;
            var guard = Guard(s, () => xr);
            Invoke(guard, "Update");
            Assert.That(s.Workspace.HasInputFocus, Is.False, "the system menu took focus");
            Invoke(guard, "OnApplicationFocus", true);
            Assert.That(s.Workspace.HasInputFocus, Is.False, "window focus does not override XR");
            xr = true;
            Invoke(guard, "Update");
            Assert.That(s.Workspace.HasInputFocus, Is.True, "back without any event");
            s.Workspace.SetInputFocus(false); // a stale report from anywhere else
            Invoke(guard, "Update");
            Assert.That(s.Workspace.HasInputFocus, Is.True, "the next frame corrects it");
            xr = false;
            Invoke(guard, "Update");
            xr = null; // the XR session ended while the system menu had focus
            Invoke(guard, "Update");
            Assert.That(s.Workspace.HasInputFocus, Is.True);
        }

        [Test]
        public void Without_XR_window_focus_dims_and_restores()
        {
            var s = Build();
            var guard = Guard(s, () => null);
            Invoke(guard, "Update");
            Assert.That(s.Workspace.HasInputFocus, Is.True, "no XR: polling leaves focus alone");
            Invoke(guard, "OnApplicationFocus", false);
            Assert.That(s.Workspace.HasInputFocus, Is.False);
            Assert.That(PanelAlpha(s.Panel), Is.EqualTo(.35f).Within(1e-5f));
            Invoke(guard, "Update");
            Assert.That(s.Workspace.HasInputFocus, Is.False, "still unfocused until the window is back");
            Invoke(guard, "OnApplicationFocus", true);
            Assert.That(s.Workspace.HasInputFocus, Is.True);
            Assert.That(PanelAlpha(s.Panel), Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void Disabling_the_guard_restores_focus()
        {
            var s = Build();
            var guard = Guard(s, () => false);
            Invoke(guard, "Update");
            Assert.That(s.Workspace.HasInputFocus, Is.False);
            Invoke(guard, "OnDisable");
            Assert.That(s.Workspace.HasInputFocus, Is.True);
            Assert.That(PanelAlpha(s.Panel), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(s.Interactors.All(i => i.activeSelf), Is.True);
        }

        [Test]
        public void Toggles_ignored_while_unfocused()
        {
            var s = Build();
            s.Workspace.SetInputFocus(false);
            s.Workspace.ToggleMenu();
            Assert.That(s.Workspace.MenuOpen, Is.False, "closed stays closed");
            Invoke(s.Workspace, "Update"); // the keyboard and ≡ poll is skipped (no throw)
            s.Workspace.SetInputFocus(true);
            s.Workspace.OpenMenu();
            s.Workspace.SetInputFocus(false);
            s.Workspace.ToggleMenu();
            Assert.That(s.Workspace.MenuOpen, Is.True, "open stays open");
            s.Workspace.SetInputFocus(true);
            s.Workspace.ToggleMenu();
            Assert.That(s.Workspace.MenuOpen, Is.False, "toggles work again once focused");
        }
    }
}
