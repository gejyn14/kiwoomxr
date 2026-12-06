using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Meta.XR;
using Oculus.Interaction;
using Oculus.Interaction.Surfaces;
using Oculus.Interaction.Editor.QuickActions;
using Oculus.Interaction.OVR.Editor.QuickActions;
using SpatialTrading.Components;
using SpatialTrading.Domain;
using SpatialTrading.Market;
using SpatialTrading.Spread;
using TMPro;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;
using Object = UnityEngine.Object;

namespace SpatialTrading.Editor
{
    /// <summary>Repeatable scene authoring using the pinned SDK's public setup APIs.</summary>
    public static class QuestShellProject
    {
        public const string ScenePath = "Assets/SpatialTrading/Scenes/TraderSpread.unity";
        private const string ScenesFolder = "Assets/SpatialTrading/Scenes";
        /// <summary>The picker shell scene TraderSpread replaces; the generator removes this one file and nothing else.</summary>
        private const string RetiredScenePath = ScenesFolder + "/FocusShell.unity";
        private const string Generated = "Assets/Generated";
        /// <summary>Editor-visible head pose for authoring only; at runtime the workspace pins itself to the tracked head.</summary>
        private static readonly Vector3 AuthoringHead = new Vector3(0f, 1.2f, 0f);
        private static TMP_FontAsset _font;

        [MenuItem("Spatial Trading/1. Configure Quest project")]
        public static void Configure()
        {
            if (Application.unityVersion != "6000.0.67f1")
                throw new BuildFailedException("Use the pinned Unity 6000.0.67f1 editor.");
            PlayerSettings.companyName = "SpatialTrading";
            PlayerSettings.productName = "Kiwoom XR";
            PlayerSettings.bundleVersion = "0.1.0";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.kiwoomxr.spatialshell");
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
            PlayerSettings.Android.bundleVersionCode = 1;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.runInBackground = false;
            PlayerSettings.Android.forceInternetPermission = true;
            QualitySettings.antiAliasing = 4;
            QualitySettings.vSyncCount = 0;

            // OpenXR requires the new Input System. This serialized Unity 6 setting is checked below.
            var playerSettings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            var input = playerSettings.FindProperty("activeInputHandler");
            if (input == null) throw new BuildFailedException("Cannot find Unity 6 activeInputHandler setting.");
            input.intValue = 1;
            playerSettings.ApplyModifiedPropertiesWithoutUndo();

            Directory.CreateDirectory(Generated);
            AssetDatabase.Refresh();
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget settings))
            {
                settings = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(settings, Generated + "/XRGeneralSettings.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, settings, true);
            }
            // Standalone settings drive Editor Play Mode with Meta XR Simulator; Android drives the APK.
            foreach (var target in new[] { BuildTargetGroup.Android, BuildTargetGroup.Standalone })
            {
                if (!settings.HasManagerSettingsForBuildTarget(target))
                    settings.CreateDefaultManagerSettingsForBuildTarget(target);
                var general = settings.SettingsForBuildTarget(target);
                general.InitManagerOnStart = true;
                if (!XRPackageMetadataStore.AssignLoader(general.Manager, "UnityEngine.XR.OpenXR.OpenXRLoader", target))
                    throw new BuildFailedException("OpenXR loader assignment failed for " + target);
                EditorUtility.SetDirty(general);
                var openxr = OpenXRSettings.GetSettingsForBuildTargetGroup(target);
                if (openxr == null) throw new BuildFailedException("OpenXR settings unavailable; finish package import first.");
                var meta = openxr.GetFeature<MetaXRFeature>();
                var touch = openxr.GetFeature<OculusTouchControllerProfile>();
                if (meta == null || touch == null) throw new BuildFailedException("Required Meta/OpenXR feature not found.");
                meta.enabled = true;
                touch.enabled = true;
                // Quest 3 has no eye tracking. Never enable an eye-gaze or eye-tracked foveation feature.
                foreach (var feature in openxr.GetFeatures<UnityEngine.XR.OpenXR.Features.OpenXRFeature>())
                    if (feature.GetType().Name.IndexOf("Eye", StringComparison.OrdinalIgnoreCase) >= 0) feature.enabled = false;
                openxr.renderMode = OpenXRSettings.RenderMode.SinglePassInstanced;
                EditorUtility.SetDirty(openxr);
            }
            EditorUtility.SetDirty(settings);

            var config = OVRProjectConfig.CachedProjectConfig;
            if (config == null) throw new BuildFailedException("Meta project config not ready; reopen after package import.");
            config.targetDeviceTypes = new System.Collections.Generic.List<OVRProjectConfig.DeviceType> { OVRProjectConfig.DeviceType.Quest3 };
            config.handTrackingSupport = OVRProjectConfig.HandTrackingSupport.ControllersAndHands;
            config.insightPassthroughSupport = OVRProjectConfig.FeatureSupport.Required;
            config.eyeTrackingSupport = OVRProjectConfig.FeatureSupport.None;
            config.faceTrackingSupport = OVRProjectConfig.FeatureSupport.None;
            config.bodyTrackingSupport = OVRProjectConfig.FeatureSupport.None;
            config.isPassthroughCameraAccessEnabled = false;
            OVRProjectConfig.CommitProjectConfig(config);
            var debuggerSettings = AssetDatabase.LoadMainAssetAtPath("Assets/Resources/ImmersiveDebuggerSettings.asset");
            if (debuggerSettings != null)
            {
                var serialized = new SerializedObject(debuggerSettings);
                serialized.FindProperty("immersiveDebuggerDisplayAtStartup").boolValue = false;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[M1] Quest configuration saved. Reopen the editor if Input System requests a restart.");
        }


        [MenuItem("Spatial Trading/2. Generate Trader Spread scene")]
        public static void GenerateScene()
        {
            if (Resources.Load<TMP_Settings>("TMP Settings") != null)
            {
                FinishSceneGeneration();
                return;
            }
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(TMP_Text).Assembly);
            var resources = Path.Combine(package.resolvedPath, "Package Resources", "TMP Essential Resources.unitypackage");
            if (!File.Exists(resources)) throw new BuildFailedException("TMP Essential Resources not found.");
            AssetDatabase.importPackageCompleted += OnTextResourcesImported;
            AssetDatabase.importPackageFailed += OnTextResourcesFailed;
            AssetDatabase.importPackageCancelled += OnTextResourcesCancelled;
            // ImportPackage is asynchronous. Batch scene generation must not use -quit.
            AssetDatabase.ImportPackage(resources, false);
        }

        private static void RemoveImportCallbacks()
        {
            AssetDatabase.importPackageCompleted -= OnTextResourcesImported;
            AssetDatabase.importPackageFailed -= OnTextResourcesFailed;
            AssetDatabase.importPackageCancelled -= OnTextResourcesCancelled;
        }

        private static void OnTextResourcesImported(string packageName)
        {
            RemoveImportCallbacks();
            EditorApplication.delayCall += FinishSceneGeneration;
        }

        private static void OnTextResourcesFailed(string packageName, string error)
        {
            RemoveImportCallbacks();
            Debug.LogError("TMP resource import failed: " + error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
        }

        private static void OnTextResourcesCancelled(string packageName) => OnTextResourcesFailed(packageName, "Cancelled");

        private static void FinishSceneGeneration()
        {
            try
            {
                GenerateSceneCore();
                if (Application.isBatchMode) EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }


        private static void GenerateSceneCore()
        {
            // Preserve any scene edited by a person. Regeneration uses a new path after explicit rename/removal.
            if (File.Exists(ScenePath)) throw new BuildFailedException("TraderSpread.unity exists. Open it, or move it aside before regenerating.");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EnsureFont();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            OVRQuickActionsAPI.AddOVRInteractionRig(false);
            var rig = Object.FindFirstObjectByType<OVRCameraRig>();
            if (rig == null) throw new BuildFailedException("Meta rig setup did not produce OVRCameraRig.");
            var manager = rig.GetComponent<OVRManager>();
            manager.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;
            manager.isInsightPassthroughEnabled = true;
            var passthrough = rig.gameObject.AddComponent<OVRPassthroughLayer>();
            passthrough.overlayType = OVROverlay.OverlayType.Underlay;
            foreach (var camera in rig.GetComponentsInChildren<Camera>(true))
            {
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.clear;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 20;
            }
            var head = rig.centerEyeAnchor;
            var eye = head.GetComponent<Camera>();

            var app = new GameObject("Trader Spread");
            var workspace = app.AddComponent<SpreadWorkspace>();
            var market = app.AddComponent<MarketDataSession>();
            market.Configure(false); // live gateway; menu 8 is the explicit synthetic preview, never a fallback
            var tray = app.AddComponent<PalmTray>();

            var layout = SpreadLayout.TraderDefault();
            var panels = ((PanelId[])Enum.GetValues(typeof(PanelId))).Select(id => BuildPanel(id, layout[id], eye)).ToArray();
            foreach (var panel in panels) panel.Bind(workspace);
            var dock = BuildDock(workspace, eye);
            var menu = BuildMenu(dock, eye);
            workspace.Configure(head, eye, market, tray, panels, dock, menu, RigInteractors(rig));
            app.AddComponent<FocusGuard>().Configure(workspace);
            BuildTray(tray, workspace, eye);
            // Default-dismissed panels (the article) are saved hidden; the runtime shows them on demand.
            foreach (var panel in panels) if (layout.IsDismissed(panel.Id)) panel.gameObject.SetActive(false);

            // TraderSpread replaces the picker shell scene and is the only build scene; the old scripts stay until their own
            // cleanup. Only that one retired scene is removed: any other scene in the folder is someone's work and is kept.
            if (File.Exists(RetiredScenePath) && !AssetDatabase.DeleteAsset(RetiredScenePath))
                throw new BuildFailedException("Could not remove " + RetiredScenePath);
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            if (!EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), ScenePath))
                throw new BuildFailedException("Could not save Trader Spread scene.");
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("[M1] Trader Spread scene generated: " + panels.Length + " grabbable panels (watchlist, chart, order book, news, balance on the eye plane; order on the hand plane; the article saved hidden, opened beside news), the dock with its 메뉴 button and app menu (saved closed), palm tray, vendor poke/ray/grab interactors.");
        }

        /// <summary>
        /// One spread panel: world canvas (1 unit = 1 mm) with poke+ray canvas pointables, backing card, the Task 13
        /// component, a top grab bar, a full-size body collider (grab volume) behind the canvas, a narrow ray-grab strip on
        /// the top edge, a kinematic Rigidbody, a one-point Grabbable whose transformer locks pitch and roll, and the
        /// bottom-right resize handle (its own Grabbable: a 55 mm grab square centred on the corner, the 34 mm triangle mark
        /// just inside it). The content builds its own close button (×).
        /// </summary>
        private static SpreadPanel BuildPanel(PanelId id, PanelRect rect, Camera eye)
        {
            var root = new GameObject("Panel " + id);
            root.transform.SetPositionAndRotation(AuthoringHead + SpreadWorkspace.LocalCenter(rect), Quaternion.identity);
            root.transform.localScale = Vector3.one * SpreadLayout.ScaleFor(rect.Plane); // hand plane: 0.7×
            var size = HoloStyle.SizeFor(rect);

            var canvasObject = new GameObject("Surface", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(CanvasGroup));
            canvasObject.transform.SetParent(root.transform, false);
            var surface = (RectTransform)canvasObject.transform;
            surface.sizeDelta = size;
            surface.localScale = Vector3.one * 0.001f;
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = eye;
            // Backing card: a soft dark plate behind the hologram frame so it reads over busy passthrough.
            Stretch(Card(surface, "Background", new Color(0f, .02f, .03f, .35f), Color.clear, 0f, 10f));

            var holo = new GameObject("Holo " + id, typeof(RectTransform));
            holo.transform.SetParent(surface, false);
            ((RectTransform)holo.transform).sizeDelta = size; // centre pivot: resizing grows about the panel centre
            HoloPanel content;
            switch (id)
            {
                case PanelId.OrderBook: content = holo.AddComponent<OrderBookPanel>(); break;
                case PanelId.News: content = holo.AddComponent<NewsPanel>(); break;
                case PanelId.Balance: content = holo.AddComponent<BalancePanel>(); break;
                case PanelId.Order: content = holo.AddComponent<OrderPanel>(); break;
                case PanelId.Watchlist: content = holo.AddComponent<WatchlistPanel>(); break;
                case PanelId.Chart: content = holo.AddComponent<ChartPanel>(); break;
                case PanelId.Article: content = holo.AddComponent<ArticlePanel>(); break;
                default: throw new BuildFailedException("No panel content for " + id);
            }
            content.Configure(_font); // fixed children are saved with the scene, so Validate can measure them

            var accent = id == PanelId.Order ? HoloStyle.Amber : HoloStyle.Cyan;
            var bar = Card(surface, "Grab bar", HoloStyle.Alpha(accent, HoloStyle.GrabMarkAlpha), Color.clear, 0f, 3f);
            var barRect = bar.rectTransform;
            barRect.anchorMin = barRect.anchorMax = barRect.pivot = new Vector2(.5f, 1f);
            barRect.anchoredPosition = new Vector2(0f, -3f);
            bar.raycastTarget = false; // the strip collider takes the ray; the bar only shows where it is

            root.AddComponent<BoxCollider>();
            var body = root.AddComponent<Rigidbody>();
            QuickActionsAPI.AddGrabInteraction(root);
            QuickActionsAPI.AddRayGrabInteraction(root);
            ConfigureGrab(root, body);
            var grabBar = new GameObject("Grab bar").AddComponent<BoxCollider>();
            grabBar.transform.SetParent(root.transform, false);
            // Ray grab only on the top strip: elsewhere a ray reaches the canvas buttons first.
            foreach (var colliderSurface in root.GetComponentsInChildren<ColliderSurface>(true)) colliderSurface.InjectCollider(grabBar);

            var handle = new GameObject("Resize handle");
            handle.transform.SetParent(root.transform, false);
            var handleCollider = handle.AddComponent<BoxCollider>();
            handleCollider.size = new Vector3(SpreadPanel.HandleHitSize, SpreadPanel.HandleHitSize, .02f);
            var handleBody = handle.AddComponent<Rigidbody>();
            QuickActionsAPI.AddGrabInteraction(handle);
            QuickActionsAPI.AddRayGrabInteraction(handle);
            ConfigureGrab(handle, handleBody);
            var markObject = new GameObject("Handle mark", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            markObject.transform.SetParent(handle.transform, false);
            var markCanvas = markObject.GetComponent<Canvas>();
            markCanvas.renderMode = RenderMode.WorldSpace;
            markCanvas.worldCamera = eye;
            var markRect = (RectTransform)markObject.transform;
            markRect.sizeDelta = Vector2.one * (SpreadPanel.HandleMarkSize * 1000f);
            markRect.localScale = Vector3.one * 0.001f;
            // The handle sits on the corner; the mark stays inside the panel, its right angle in the corner.
            markRect.localPosition = new Vector3(-SpreadPanel.HandleMarkSize * .5f, SpreadPanel.HandleMarkSize * .5f, -.001f);
            var triangle = new GameObject("Triangle", typeof(RectTransform)).AddComponent<CornerHandleGraphic>();
            triangle.rectTransform.SetParent(markRect, false);
            Stretch(triangle);
            triangle.color = HoloStyle.Alpha(accent, .9f);
            triangle.raycastTarget = false;

            SpinSide(id, rect, out var spinBelow, out var spinRight);
            var spin = new GameObject("Spin handle");
            spin.transform.SetParent(root.transform, false);
            var spinCollider = spin.AddComponent<BoxCollider>();
            spinCollider.size = new Vector3(SpreadPanel.HandleHitSize, SpreadPanel.HandleHitSize, .02f);
            var spinBody = spin.AddComponent<Rigidbody>();
            QuickActionsAPI.AddGrabInteraction(spin);
            QuickActionsAPI.AddRayGrabInteraction(spin);
            ConfigureGrab(spin, spinBody);
            var spinMarkObject = new GameObject("Spin mark", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            spinMarkObject.transform.SetParent(spin.transform, false);
            var spinCanvas = spinMarkObject.GetComponent<Canvas>();
            spinCanvas.renderMode = RenderMode.WorldSpace;
            spinCanvas.worldCamera = eye;
            var spinRect = (RectTransform)spinMarkObject.transform;
            spinRect.sizeDelta = Vector2.one * (SpreadPanel.HandleMarkSize * 1000f);
            spinRect.localScale = Vector3.one * 0.001f;
            spinRect.localPosition = new Vector3(0f, 0f, -.001f);
            spinMarkObject.GetComponent<CanvasGroup>().alpha = HoloStyle.GrabMarkAlpha;
            var ring = new GameObject("Ring", typeof(RectTransform)).AddComponent<SpinHandleGraphic>();
            ring.rectTransform.SetParent(spinRect, false);
            Stretch(ring);
            ring.color = HoloStyle.Alpha(accent, .9f);
            ring.raycastTarget = false;

            AddCanvasInteractions(canvasObject);

            var panel = root.AddComponent<SpreadPanel>();
            panel.Configure(id, null, content, surface, canvasObject.GetComponent<CanvasGroup>(), root.GetComponent<BoxCollider>(),
                grabBar, root.GetComponent<Grabbable>(), handle.transform, handleCollider, handle.GetComponent<Grabbable>(),
                markObject.GetComponent<CanvasGroup>(), bar);
            panel.ConfigureSpin(spin.transform, spinCollider, spin.GetComponent<Grabbable>(), spinMarkObject.GetComponent<CanvasGroup>(), spinBelow, spinRight);
            panel.ApplySize(rect);
            return panel;
        }

        /// <summary>Where a panel's spin handle goes: above, centred; below, centred, when that square hits a neighbour;
        /// below and right when both do.</summary>
        private static void SpinSide(PanelId id, PanelRect rect, out bool below, out bool right)
        {
            below = SpinSquareHitsOthers(id, rect, false, false);
            right = below && SpinSquareHitsOthers(id, rect, true, false);
        }

        /// <summary>Whether the 55 mm spin grab square of a default eye-plane panel, at the given side, overlaps another
        /// default eye-plane panel. Workspace metres. The dock is on the hand plane, so it is not a neighbour. Default-dismissed panels (the article) never sit at their default rect, so they neither test
        /// nor count as neighbours.</summary>
        private static bool SpinSquareHitsOthers(PanelId id, PanelRect rect, bool below, bool right)
        {
            var layout = SpreadLayout.TraderDefault();
            if (rect.Plane != SpatialTrading.Domain.Plane.Eye || layout.IsDismissed(id)) return false;
            var cell = SpreadLayout.CellMetersFor(rect.Plane);
            var centre = SpreadWorkspace.LocalCenter(rect);
            var size = HoloStyle.SizeFor(rect) * .001f;
            var at = SpreadPanel.SpinHandleOffset(size.x, size.y, below, right, 1f); // eye plane only
            float x = centre.x + at.x, y = centre.y + at.y;
            var half = SpreadPanel.HandleHitSize * .5f;
            float x0 = x - half, x1 = x + half, y0 = y - half, y1 = y + half;
            foreach (PanelId otherId in Enum.GetValues(typeof(PanelId)))
            {
                var o = layout[otherId];
                if (otherId == id || o.Plane != SpatialTrading.Domain.Plane.Eye || layout.IsDismissed(otherId)) continue;
                if (x0 < (o.X + o.Width) * cell && x1 > o.X * cell && y0 < (o.Y + o.Height) * cell && y1 > o.Y * cell) return true;
            }
            return false;
        }

        /// <summary>Panels with a dock button (every panel but the article).</summary>
        private static int DockedCount => ((PanelId[])Enum.GetValues(typeof(PanelId))).Count(SpreadLayout.Docked);

        /// <summary>One-point grab, kinematic, no throw; rotation X and Z locked (pitch and roll stay 0), scale fixed.</summary>
        private static void ConfigureGrab(GameObject target, Rigidbody body)
        {
            body.isKinematic = true;
            body.useGravity = false;
            var grabbable = target.GetComponent<Grabbable>();
            if (grabbable == null) throw new BuildFailedException("SDK did not create Grabbable on " + target.name);
            var transformer = target.AddComponent<GrabFreeTransformer>();
            var zero = new TransformerUtils.ConstrainedAxis { ConstrainAxis = true, AxisRange = new TransformerUtils.FloatRange { Min = 0, Max = 0 } };
            transformer.InjectOptionalRotationConstraints(new TransformerUtils.RotationConstraints
            { XAxis = zero, YAxis = TransformerUtils.ConstrainedAxis.Unconstrained, ZAxis = zero });
            var one = new TransformerUtils.ConstrainedAxis { ConstrainAxis = true, AxisRange = new TransformerUtils.FloatRange { Min = 1, Max = 1 } };
            transformer.InjectOptionalScaleConstraints(new TransformerUtils.ScaleConstraints
            { ConstraintsAreRelative = true, XAxis = one, YAxis = one, ZAxis = one });
            grabbable.MaxGrabPoints = 1;
            grabbable.InjectOptionalOneGrabTransformer(transformer);
            grabbable.InjectOptionalTwoGrabTransformer(transformer);
            grabbable.InjectOptionalRigidbody(body);
            grabbable.InjectOptionalThrowWhenUnselected(false);
            grabbable.InjectOptionalKinematicWhileSelected(true);
        }

        /// <summary>The always-visible restore dock on the near hand plane beside the 주문창, pinned at its right end, with poke and ray canvas interactions.</summary>
        private static SpreadDock BuildDock(SpreadWorkspace workspace, Camera eye)
        {
            var dock = BuildDockCanvas("Spread Dock", null, workspace, eye);
            dock.transform.SetPositionAndRotation(AuthoringHead + SpreadDock.LocalTopRight, Quaternion.identity);
            return dock;
        }

        /// <summary>One dock: a root at <see cref="SpreadDock.Scale"/> under <paramref name="parent"/> (or in the scene), its
        /// world-space canvas with the background card, the <see cref="SpreadDock"/> bound to the workspace, and poke and ray
        /// canvas interactions. The fixed dock and the palm dock are both built here so they cannot drift.</summary>
        private static SpreadDock BuildDockCanvas(string name, Transform parent, SpreadWorkspace workspace, Camera eye)
        {
            var root = new GameObject(name);
            if (parent != null) root.transform.SetParent(parent, false);
            root.transform.localScale = Vector3.one * SpreadDock.Scale;
            var canvasObject = new GameObject("Dock surface", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(root.transform, false);
            var surface = (RectTransform)canvasObject.transform;
            surface.localScale = Vector3.one * 0.001f;
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = eye;
            Stretch(Card(surface, "Background", HoloStyle.PanelFill, HoloStyle.Alpha(HoloStyle.Cyan, .55f), HoloStyle.LineWidth, 12f));
            var dock = root.AddComponent<SpreadDock>();
            dock.Configure(workspace, surface, _font);
            AddCanvasInteractions(canvasObject);
            return dock;
        }

        /// <summary>The app menu card (its own world canvas with poke and ray canvas interactions), saved closed with its
        /// bottom-right corner where <see cref="SpreadWorkspace"/> opens it: above the dock's 메뉴 button, nearer the viewer.</summary>
        private static AppMenu BuildMenu(SpreadDock dock, Camera eye)
        {
            var root = new GameObject("App Menu");
            var menu = root.AddComponent<AppMenu>();
            menu.Configure(_font, eye);
            var canvasObject = menu.Canvas.gameObject;
            canvasObject.SetActive(true); // bound open, as it will be used; saved closed
            AddCanvasInteractions(canvasObject);
            root.transform.localScale = Vector3.one * AppMenu.Scale; // before MenuCorner: the corners are world positions
            root.transform.SetPositionAndRotation(MenuCorner(dock), Quaternion.identity);

            // Grabbed like a panel: hand grab on the whole card, ray grab on a top strip only. Both colliders are sized and seated
            // by AppMenu.ConfigureGrab (and re-sized per scale by AppMenu.Place): the body just behind the canvas plane like a
            // panel's, the strip at the plane over the title area, where no button sits.
            var body = root.AddComponent<Rigidbody>();
            var bodyCollider = new GameObject("Menu grab body").AddComponent<BoxCollider>();
            bodyCollider.transform.SetParent(root.transform, false);
            var parts = new List<GameObject> { bodyCollider.gameObject };
            parts.AddRange(QuickActionsAPI.AddGrabInteraction(root));
            parts.AddRange(QuickActionsAPI.AddRayGrabInteraction(root));
            ConfigureGrab(root, body);
            // The ray wizard's optional "Raycast Collider" finds only a collider on the root itself and otherwise adds a big trigger
            // sphere there; the ray surfaces use the strip alone and the hand grab the body child, so drop any such root collider.
            foreach (var stray in root.GetComponents<Collider>()) Object.DestroyImmediate(stray);
            var strip = new GameObject("Grab bar").AddComponent<BoxCollider>();
            strip.transform.SetParent(root.transform, false);
            // Ray grab only on the top strip: elsewhere a ray reaches the card's buttons first.
            foreach (var colliderSurface in root.GetComponentsInChildren<ColliderSurface>(true)) colliderSurface.InjectCollider(strip);
            parts.Add(strip.gameObject);

            var mark = Card((RectTransform)canvasObject.transform, "Grab mark", HoloStyle.Alpha(HoloStyle.Cyan, HoloStyle.GrabMarkAlpha), Color.clear, 0f, 3f);
            var markRect = mark.rectTransform;
            markRect.anchorMin = markRect.anchorMax = markRect.pivot = new Vector2(.5f, 1f);
            markRect.anchoredPosition = new Vector2(0f, -3f);
            markRect.sizeDelta = new Vector2(HoloStyle.GrabMarkWidthMm(HoloStyle.GrabStripWidthMm(AppMenu.WidthMm)), HoloStyle.GrabMarkHeightMm);
            mark.raycastTarget = false; // the strip collider takes the ray; the mark only shows where it is

            menu.ConfigureGrab(root.GetComponent<Grabbable>(), bodyCollider, strip, parts.ToArray(), mark);
            foreach (var part in parts) part.SetActive(false); // saved closed
            canvasObject.SetActive(false);
            return menu;
        }

        /// <summary>Where the open menu's bottom-right corner goes (as SpreadWorkspace.PlaceMenu, authoring origin, no yaw):
        /// <see cref="AppMenu.LiftMm"/> above the 메뉴 button's top-right corner and <see cref="AppMenu.NearerMm"/> nearer.</summary>
        private static Vector3 MenuCorner(SpreadDock dock)
        {
            var corners = new Vector3[4];
            dock.MenuButtonRect.GetWorldCorners(corners);
            return corners[2] + new Vector3(0f, AppMenu.LiftMm * .001f, -AppMenu.NearerMm * .001f);
        }

        /// <summary>The rig's poke, ray and grab interactor objects, which the workspace switches off while the system menu
        /// has input focus.</summary>
        private static GameObject[] RigInteractors(OVRCameraRig rig) =>
            rig.GetComponentsInChildren<PokeInteractor>(true).Select(i => i.gameObject)
                .Concat(rig.GetComponentsInChildren<RayInteractor>(true).Select(i => i.gameObject))
                .Concat(GrabInteractors(rig))
                .Distinct().ToArray();

        private static System.Collections.Generic.IEnumerable<GameObject> GrabInteractors(OVRCameraRig rig) =>
            rig.GetComponentsInChildren<GrabInteractor>(true).Select(i => i.gameObject)
                .Concat(rig.GetComponentsInChildren<Oculus.Interaction.HandGrab.HandGrabInteractor>(true).Select(i => i.gameObject))
                .Concat(rig.GetComponentsInChildren<DistanceGrabInteractor>(true).Select(i => i.gameObject))
                .Concat(rig.GetComponentsInChildren<Oculus.Interaction.HandGrab.DistanceHandGrabInteractor>(true).Select(i => i.gameObject));

        /// <summary>The palm tray: an inactive root that follows the left palm, hosting a second dock (built as the fixed dock is)
        /// centred on the root, as <see cref="PalmTray.Refresh"/> keeps it. No grab icons and no reset button.</summary>
        private static void BuildTray(PalmTray tray, SpreadWorkspace workspace, Camera eye)
        {
            var root = new GameObject("Palm Tray");
            root.transform.SetPositionAndRotation(AuthoringHead + PalmTray.PinnedOffset, Quaternion.identity);
            var dock = BuildDockCanvas("Palm Dock", root.transform, workspace, eye);
            dock.transform.localRotation = Quaternion.identity;
            dock.transform.localPosition = new Vector3(dock.Canvas.sizeDelta.x * .5f * SpreadDock.Scale * .001f,
                SpreadDock.HeightMm * .5f * SpreadDock.Scale * .001f, 0f);
            tray.Configure(workspace, root.transform, dock);
            root.SetActive(false);
        }

        private static SpatialCardGraphic Card(Transform parent, string name, Color fill, Color edge, float edgeWidth, float radius)
        {
            var graphic = new GameObject(name, typeof(RectTransform)).AddComponent<SpatialCardGraphic>();
            graphic.rectTransform.SetParent(parent, false);
            graphic.color = fill;
            graphic.BottomColor = new Color(fill.r * .55f, fill.g * .55f, fill.b * .6f, fill.a);
            graphic.EdgeColor = edge;
            graphic.EdgeWidth = edgeWidth;
            graphic.Radius = radius;
            graphic.raycastTarget = false;
            return graphic;
        }

        private static TextMeshProUGUI Text(Transform parent, string name, string text, float size, Color color)
        {
            var label = new GameObject(name, typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            label.rectTransform.SetParent(parent, false);
            label.font = _font;
            label.fontSize = Mathf.Max(size, HoloStyle.MinText);
            label.enableAutoSizing = false;
            label.color = color;
            label.text = text;
            label.richText = false;
            label.raycastTarget = false;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            return label;
        }

        private static void Stretch(Graphic graphic)
        {
            var r = graphic.rectTransform;
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.pivot = new Vector2(.5f, .5f);
            r.offsetMin = r.offsetMax = Vector2.zero;
            r.SetAsFirstSibling();
            if (graphic is TMP_Text) r.SetAsLastSibling();
        }

        [MenuItem("Spatial Trading/7. Connect to local gateway")]
        public static void UseGateway()
        {
            if (!MarketDataSession.AllowedGateway(EditorPrefs.GetString(MarketDataSession.EditorUrlPref, string.Empty)) ||
                EditorPrefs.GetString(MarketDataSession.EditorTokenPref, string.Empty).Length == 0)
                Debug.LogWarning("[Gateway] Set the stream address and pairing token first (Spatial Trading → 9). " +
                    "Until then the shell shows GATEWAY_CONFIGURATION_REQUIRED.");
            SetPreview(false);
        }
        // Stored per user in EditorPrefs, outside the project and every build.
        [MenuItem("Spatial Trading/9. Set gateway stream address and pairing token")]
        public static void ConfigureGateway() => GatewaySettingsWindow.Open();
        [MenuItem("Spatial Trading/8. Preview with synthetic data")]
        public static void UsePreview() => SetPreview(true);
        private static void SetPreview(bool preview)
        {
            var workspace = Object.FindFirstObjectByType<SpreadWorkspace>();
            if (workspace == null) throw new BuildFailedException("Open the Trader Spread scene first.");
            if (Application.isPlaying) workspace.SetPreview(preview);
            else
            {
                var market = Object.FindFirstObjectByType<MarketDataSession>();
                market.Configure(preview);
                EditorUtility.SetDirty(market);
                EditorSceneManager.MarkSceneDirty(market.gameObject.scene);
                EditorSceneManager.SaveScene(market.gameObject.scene);
            }
        }

        [MenuItem("Spatial Trading/3. Validate scene and build configuration")]
        public static void Validate()
        {
            if (!File.Exists(ScenePath)) throw new BuildFailedException("Generate Trader Spread scene first.");
            if (File.Exists(RetiredScenePath)) throw new BuildFailedException("The retired picker scene is still present: " + RetiredScenePath);
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new BuildFailedException("Leave Play Mode before validating or building.");
            // Opening a scene in Single mode can discard unsaved edits. Never do that as a side
            // effect of validation/build, and never validate unsaved data then build older disk data.
            for (var index = 0; index < UnityEngine.SceneManagement.SceneManager.sceneCount; index++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(index).isDirty)
                    throw new BuildFailedException("Save your open scene changes before validating or building.");
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != ScenePath)
                EditorSceneManager.OpenScene(ScenePath);
            if (EditorBuildSettings.scenes.Length != 1 || EditorBuildSettings.scenes[0].path != ScenePath || !EditorBuildSettings.scenes[0].enabled)
                throw new BuildFailedException("TraderSpread.unity must be the only scene in build settings.");
            var rig = Object.FindFirstObjectByType<OVRCameraRig>();
            if (rig == null || Object.FindObjectsByType<SpreadWorkspace>(FindObjectsSortMode.None).Length != 1 ||
                Object.FindObjectsByType<MarketDataSession>(FindObjectsSortMode.None).Length != 1 ||
                Object.FindObjectsByType<PalmTray>(FindObjectsSortMode.None).Length != 1)
                throw new BuildFailedException("Expected one SpreadWorkspace, MarketDataSession, PalmTray and an OVRCameraRig.");
            var manager = rig.GetComponent<OVRManager>();
            var passthrough = rig.GetComponent<OVRPassthroughLayer>();
            if (manager == null || !manager.isInsightPassthroughEnabled || passthrough == null ||
                passthrough.overlayType != OVROverlay.OverlayType.Underlay)
                throw new BuildFailedException("Passthrough is not configured.");
            if (rig.GetComponentsInChildren<PokeInteractor>(true).Length == 0 ||
                rig.GetComponentsInChildren<RayInteractor>(true).Length == 0)
                throw new BuildFailedException("The rig is missing required poke/ray interactors.");
            var config = OVRProjectConfig.CachedProjectConfig;
            if (config == null || config.handTrackingSupport != OVRProjectConfig.HandTrackingSupport.ControllersAndHands ||
                config.insightPassthroughSupport != OVRProjectConfig.FeatureSupport.Required)
                throw new BuildFailedException("Quest requires hands/controllers and passthrough support.");
            if (config.eyeTrackingSupport != OVRProjectConfig.FeatureSupport.None || config.isPassthroughCameraAccessEnabled)
                throw new BuildFailedException("The M1 shell does not use eye tracking or raw camera access.");
            var settings = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Android);
            if (settings == null || settings.Manager == null ||
                !settings.Manager.activeLoaders.Any(loader => loader is UnityEngine.XR.OpenXR.OpenXRLoader))
                throw new BuildFailedException("Android OpenXR loader is missing.");
            var openxr = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            if (openxr == null || openxr.GetFeature<MetaXRFeature>()?.enabled != true ||
                openxr.GetFeature<OculusTouchControllerProfile>()?.enabled != true)
                throw new BuildFailedException("Meta XR or Oculus Touch OpenXR feature is disabled.");
            if (PlayerSettings.Android.targetArchitectures != AndroidArchitecture.ARM64 ||
                PlayerSettings.GetScriptingBackend(NamedBuildTarget.Android) != ScriptingImplementation.IL2CPP)
                throw new BuildFailedException("Android must use ARM64 IL2CPP.");

            ValidateCanvasSurfaces();
            ValidateDock();
            ValidateMenu();
            ValidateFocus(rig);
            var panels = Object.FindObjectsByType<SpreadPanel>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var panelCount = Enum.GetValues(typeof(PanelId)).Length;
            if (panels.Length != panelCount) throw new BuildFailedException("Expected " + panelCount + " SpreadPanels, found " + panels.Length + ".");
            foreach (PanelId id in Enum.GetValues(typeof(PanelId)))
                if (panels.Count(p => p.Id == id) != 1) throw new BuildFailedException("Expected exactly one panel for " + id + ".");
            var defaults = SpreadLayout.TraderDefault();
            foreach (var panel in panels)
            {
                if (panel.Content == null || panel.Handle == null) throw new BuildFailedException("Unbound SpreadPanel " + panel.name);
                if (panel.gameObject.activeSelf == defaults.IsDismissed(panel.Id))
                    throw new BuildFailedException(panel.name + (defaults.IsDismissed(panel.Id) ? " is dismissed by default and must be saved inactive."
                        : " must be saved active."));
                ValidateDefaultPlacement(panel, defaults[panel.Id]);
                if (!Flat(panel.transform.rotation) || !Flat(panel.GetComponentInChildren<Canvas>(true).transform.rotation))
                    throw new BuildFailedException("Panel " + panel.name + " is pitched or rolled; spread panels are flat and front-facing.");
                var canvas = panel.GetComponentInChildren<Canvas>(true);
                if (canvas.renderMode != RenderMode.WorldSpace || canvas.worldCamera == null || canvas.GetComponent<GraphicRaycaster>() == null)
                    throw new BuildFailedException("Invalid world-space canvas on " + panel.name);
                if (canvas.GetComponentsInChildren<PointableCanvas>(true).Length != 2 ||
                    canvas.GetComponentsInChildren<PokeInteractable>(true).Length == 0 ||
                    canvas.GetComponentsInChildren<RayInteractable>(true).Length == 0)
                    throw new BuildFailedException("Missing poke/ray canvas bindings on " + panel.name);
                if (panel.GetComponent<Grabbable>() == null || panel.GetComponent<GrabFreeTransformer>() == null ||
                    panel.GetComponent<Rigidbody>()?.isKinematic != true || panel.GetComponent<BoxCollider>() == null ||
                    panel.GetComponent<Grabbable>().MaxGrabPoints != 1)
                    throw new BuildFailedException("Missing standard grab setup on " + panel.name);
                if (panel.Handle.GetComponent<Grabbable>() == null || panel.Handle.GetComponent<GrabFreeTransformer>() == null)
                    throw new BuildFailedException("Missing resize handle grab on " + panel.name);
                if (panel.SpinHandle == null || panel.SpinHandle.GetComponent<Grabbable>() == null ||
                    panel.SpinHandle.GetComponent<GrabFreeTransformer>() == null)
                    throw new BuildFailedException("Missing spin handle grab on " + panel.name);
            }
            ValidateTargets(panels);
            if (Object.FindObjectsByType<PointableCanvasModule>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length != 1)
                throw new BuildFailedException("Expected exactly one SDK PointableCanvasModule.");
            foreach (var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
                foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                {
                    if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject) > 0)
                        throw new BuildFailedException("Missing script on " + transform.name);
                    foreach (var label in transform.GetComponents<TMP_Text>())
                    {
                        if (label.font == null) throw new BuildFailedException("Missing font on " + transform.name);
                        if (label.fontSize < HoloStyle.MinText || (label.enableAutoSizing && label.fontSizeMin < HoloStyle.MinText))
                            throw new BuildFailedException("Text below " + HoloStyle.MinText + " on " + transform.name);
                        var number = label.name.Contains("Price") || label.name.Contains("Qty");
                        if (number && (label.fontSize < HoloStyle.MinNumber || (label.enableAutoSizing && label.fontSizeMin < HoloStyle.MinNumber)))
                            throw new BuildFailedException("Price/quantity text below " + HoloStyle.MinNumber + " on " + transform.name);
                    }
                }
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty)
                throw new BuildFailedException("Scene setup changed while loading. Review/save it, then validate again.");
            Debug.Log("[M1] Static scene/build validation passed. This does not validate headset behavior.");
        }

        /// <summary>The SDK's poke and ray canvas bindings, re-seated to cover the whole canvas. The quick action places its
        /// surface at the canvas pivot before stretching it, which leaves it centred on that pivot; for a corner-pivoted canvas
        /// (the docks, the menu card) that is a corner, so the anchored offset is cleared here.</summary>
        private static void AddCanvasInteractions(GameObject canvasObject)
        {
            QuickActionsAPI.AddPokeCanvasInteraction(canvasObject);
            QuickActionsAPI.AddRayCanvasInteraction(canvasObject);
            foreach (var pointable in canvasObject.GetComponentsInChildren<PointableCanvas>(true))
            {
                var rect = (RectTransform)pointable.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.pivot = new Vector2(.5f, .5f);
                rect.offsetMin = rect.offsetMax = Vector2.zero;
            }
        }

        /// <summary>Every poke and ray canvas surface covers its canvas exactly: its clip box is centred on the canvas rect and
        /// the same size. The SDK's quick action centres the surface on the canvas pivot, so a canvas pivoted at a corner (the
        /// docks, the menu card) would otherwise answer only around that corner and let rays fall through to what is behind.</summary>
        private static void ValidateCanvasSurfaces()
        {
            foreach (var pointable in Object.FindObjectsByType<PointableCanvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var canvas = pointable.transform.parent as RectTransform;
                if (canvas == null || canvas.GetComponent<Canvas>() == null)
                    throw new BuildFailedException(pointable.name + " is not directly under its canvas.");
                var clippers = pointable.GetComponentsInChildren<BoundsClipper>(true);
                if (clippers.Length == 0) throw new BuildFailedException(pointable.name + " on " + canvas.name + " has no clip box.");
                var rect = canvas.rect;
                var rt = pointable.GetComponent<RectTransform>();
                if (rt == null || rt.anchorMin != Vector2.zero || rt.anchorMax != Vector2.one || rt.offsetMin != Vector2.zero || rt.offsetMax != Vector2.zero)
                    throw new BuildFailedException(pointable.name + " on " + canvas.name + " must stretch to its canvas (anchors (0,0)-(1,1), zero offsets) to follow it as it resizes.");
                foreach (var clipper in clippers)
                {
                    var centre = canvas.InverseTransformPoint(clipper.transform.TransformPoint(clipper.Position));
                    if (Mathf.Abs(centre.x - rect.center.x) > .5f || Mathf.Abs(centre.y - rect.center.y) > .5f ||
                        Mathf.Abs(clipper.Size.x - rect.width) > .5f || Mathf.Abs(clipper.Size.y - rect.height) > .5f)
                        throw new BuildFailedException(pointable.name + " on " + canvas.transform.root.name + "/" + canvas.name +
                            " does not cover its canvas: centre (" + centre.x + ", " + centre.y + ") size (" + clipper.Size.x + ", " +
                            clipper.Size.y + "), canvas centre (" + rect.center.x + ", " + rect.center.y + ") size (" + rect.width + ", " +
                            rect.height + ").");
                }
            }
        }

        /// <summary>The fixed dock (the workspace's bound dock) and the palm dock under the tray root are the only two docks.
        /// Palm gesture detection is on, the tray root is saved inactive, and each dock's entries are the panel buttons, 기본 배치로
        /// and the menu button (last), every button at least 55 canvas mm, with a world-space canvas, poke and ray bindings. The
        /// fixed dock sits at its default spot at the 0.7x hand-plane scale and (at its widest, every docked panel dismissed)
        /// clears every shown default hand-plane panel's rect; the palm dock is at the same scale, unrotated under the tray.</summary>
        private static void ValidateDock()
        {
            var workspace = Object.FindFirstObjectByType<SpreadWorkspace>();
            var tray = Object.FindFirstObjectByType<PalmTray>();
            if (tray == null) throw new BuildFailedException("Expected one PalmTray.");
            var dock = new SerializedObject(workspace).FindProperty("_dock").objectReferenceValue as SpreadDock;
            var docks = Object.FindObjectsByType<SpreadDock>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (docks.Length != 2 || dock == null || dock.Canvas == null || tray.Dock == null || tray.Dock == dock || tray.Dock.Canvas == null ||
                !docks.Contains(dock) || !docks.Contains(tray.Dock))
                throw new BuildFailedException("Expected the workspace's SpreadDock and one palm SpreadDock.");
            if (!tray.PalmGesture) throw new BuildFailedException("Palm gesture detection must be on by default.");
            if (PalmTray.PinnedOffset.z >= SpreadWorkspace.HandDistance - 0.03f)
                throw new BuildFailedException("The pinned palm dock must sit nearer than the hand plane.");
            if (tray.TrayRoot == null || tray.TrayRoot.gameObject.activeSelf) throw new BuildFailedException("The palm tray must be saved inactive.");
            if (!tray.Dock.transform.IsChildOf(tray.TrayRoot) || dock.transform.IsChildOf(tray.TrayRoot))
                throw new BuildFailedException("The palm dock must sit under the tray root and the fixed dock outside it.");
            ValidateDockButtons(dock, "Dock");
            ValidateDockButtons(tray.Dock, "Palm dock");
            var palmEntries = tray.Dock.Entries;
            var fixedEntries = dock.Entries;
            if (palmEntries.Length != fixedEntries.Length || palmEntries.Where((e, i) => e.Kind != fixedEntries[i].Kind).Any())
                throw new BuildFailedException("The palm dock must have the same entries, in the same order, as the fixed dock.");
            if ((tray.Dock.transform.localScale - Vector3.one * SpreadDock.Scale).sqrMagnitude > 1e-8f || !Flat(tray.Dock.transform.rotation))
                throw new BuildFailedException("The palm dock is not flat at 0.7x scale.");
            var dockedCount = DockedCount;
            var topRight = dock.transform.position - AuthoringHead;
            if ((topRight - SpreadDock.LocalTopRight).sqrMagnitude > 1e-8f || !Flat(dock.transform.rotation) ||
                (dock.transform.localScale - Vector3.one * SpreadDock.Scale).sqrMagnitude > 1e-8f)
                throw new BuildFailedException("Dock is not at its flat default position and 0.7x scale on the hand plane beside the 주문창.");
            var right = topRight.x;
            var left = right - SpreadLayout.DockWidthMm(dockedCount) * SpreadDock.Scale * .001f;
            var top = topRight.y;
            var bottom = top - SpreadDock.HeightMm * SpreadDock.Scale * .001f;
            var defaults = SpreadLayout.TraderDefault();
            foreach (PanelId id in Enum.GetValues(typeof(PanelId)))
            {
                var r = defaults[id];
                if (r.Plane != SpatialTrading.Domain.Plane.Hand || defaults.IsDismissed(id)) continue;
                var cell = SpreadLayout.HandCellMeters;
                var overlapX = left < (r.X + r.Width) * cell && right > r.X * cell;
                var overlapY = bottom < (r.Y + r.Height) * cell + SpreadWorkspace.HandHeight && top > r.Y * cell + SpreadWorkspace.HandHeight;
                if (overlapX && overlapY) throw new BuildFailedException("Dock overlaps the default " + id + " panel.");
            }
        }

        /// <summary>One dock's entries (panel buttons, then 기본 배치로, then the menu button, last), button sizes and canvas bindings.</summary>
        private static void ValidateDockButtons(SpreadDock dock, string label)
        {
            var entries = dock.Entries;
            var dockedCount = DockedCount;
            if (entries.Length != dockedCount + 2) throw new BuildFailedException(label + " needs a button per docked panel, the reset button and the menu button.");
            for (var i = 0; i < entries.Length; i++)
            {
                var want = i < dockedCount ? SpreadDock.EntryKind.Panel : i == dockedCount ? SpreadDock.EntryKind.Reset : SpreadDock.EntryKind.Menu;
                if (entries[i] == null || entries[i].Kind != want)
                    throw new BuildFailedException(label + " entries must be the panel buttons, then 기본 배치로, then the menu button (one, last).");
            }
            if (dock.MenuButtonRect != entries[entries.Length - 1].Rect) throw new BuildFailedException("The " + label + "'s menu button is not its last entry.");
            foreach (var entry in entries)
            {
                if (entry == null || entry.Button == null || entry.Rect == null || entry.Collider == null)
                    throw new BuildFailedException(label + " button is unbound.");
                if (entry.Rect.sizeDelta.x < 55f || entry.Rect.sizeDelta.y < 55f)
                    throw new BuildFailedException(label + " button " + entry.Rect.name + " is under 55 mm.");
            }
            var canvas = dock.Canvas.GetComponent<Canvas>();
            if (canvas == null || canvas.renderMode != RenderMode.WorldSpace || canvas.worldCamera == null ||
                canvas.GetComponentsInChildren<PokeInteractable>(true).Length == 0 || canvas.GetComponentsInChildren<RayInteractable>(true).Length == 0)
                throw new BuildFailedException(label + " canvas is missing world-space or poke/ray bindings.");
        }

        /// <summary>
        /// The app menu: one card, bound to the workspace, saved closed, flat, with a world-space canvas carrying poke and
        /// ray canvas bindings, seated where the workspace opens it (just above the dock's 메뉴 button, nearer the viewer). Its
        /// texts (and the 메뉴 button's label) use the project font, which has every glyph of the menu's copy; that label is
        /// 메뉴, or ⚙ only when the project font has U+2699. A copy is opened in a
        /// scratch preview scene (the saved scene is never touched) with each kind of link line: every line fits its row,
        /// every button is at least 55 mm with press feedback and inside the card, and the open card clears the dock. The
        /// dock's right end is pinned, so the 메뉴 button does not move as the dock grows.
        /// </summary>
        private static void ValidateMenu()
        {
            var menus = Object.FindObjectsByType<AppMenu>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (menus.Length != 1 || menus[0].Canvas == null) throw new BuildFailedException("Expected one AppMenu with its card canvas.");
            var menu = menus[0];
            var workspace = Object.FindFirstObjectByType<SpreadWorkspace>();
            if (new SerializedObject(workspace).FindProperty("_menu").objectReferenceValue != menu)
                throw new BuildFailedException("The workspace is not bound to the app menu.");
            if (menu.IsOpen) throw new BuildFailedException("The app menu must be saved closed.");
            ValidateMenuGrab(menu);
            var canvas = menu.Canvas.GetComponent<Canvas>();
            if (canvas == null || canvas.renderMode != RenderMode.WorldSpace || canvas.worldCamera == null || canvas.GetComponent<GraphicRaycaster>() == null ||
                canvas.GetComponentsInChildren<PointableCanvas>(true).Length != 2 ||
                canvas.GetComponentsInChildren<PokeInteractable>(true).Length == 0 || canvas.GetComponentsInChildren<RayInteractable>(true).Length == 0)
                throw new BuildFailedException("App menu canvas is missing world-space or poke/ray bindings.");
            var dock = new SerializedObject(workspace).FindProperty("_dock").objectReferenceValue as SpreadDock;
            if (!Flat(menu.transform.rotation) || (menu.transform.position - MenuCorner(dock)).sqrMagnitude > 1e-8f ||
                (menu.transform.localScale - Vector3.one * AppMenu.Scale).sqrMagnitude > 1e-8f)
                throw new BuildFailedException("The app menu is not flat, 0.7x scaled and seated above the dock's menu button.");

            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(Generated + "/NotoSansKR.asset");
            if (font == null) throw new BuildFailedException("Project font missing: " + Generated + "/NotoSansKR.asset");
            var gearLabel = dock.MenuButtonRect.GetComponentInChildren<TMP_Text>(true);
            var palmTray = Object.FindFirstObjectByType<PalmTray>();
            if (palmTray == null) throw new BuildFailedException("Expected one PalmTray.");
            var palmGearLabel = palmTray.Dock.MenuButtonRect.GetComponentInChildren<TMP_Text>(true);
            var texts = menu.GetComponentsInChildren<TMP_Text>(true).Append(gearLabel).Append(palmGearLabel).ToArray();
            foreach (var text in texts)
                if (text == null || text.font != font) throw new BuildFailedException("App menu text " + (text != null ? text.name : "(none)") + " must use the project font.");
            foreach (var label in new[] { gearLabel, palmGearLabel })
                if (label.text != "메뉴" && !(label.text == "\u2699" && MissingGlyphs(font, "\u2699").Length == 0))
                    throw new BuildFailedException("The dock's menu button (" + label.transform.root.name + ") must read 메뉴, or ⚙ only when the project font has U+2699; found \"" + label.text + "\".");
            if (gearLabel.text != palmGearLabel.text) throw new BuildFailedException("The palm dock's menu label must match the fixed dock's.");
            var live = new LinkSnapshot(false, true, null, null, false, 15d);
            var copy = string.Concat(texts.Select(t => t.text)) + MenuStatus.PreviewText + MenuStatus.GatewayDown + MenuStatus.GatewayConnecting +
                MenuStatus.GatewayUp + MenuStatus.KiwoomUnknown + MenuStatus.KiwoomDown + MenuStatus.Kiwoom(live).text + "0123456789" +
                AppMenu.QuitHintText + AppMenu.SystemHintText;
            var missing = MissingGlyphs(font, copy);
            if (missing.Length > 0)
                throw new BuildFailedException("The project font has no glyph for " +
                    string.Join(" ", missing.Select(c => "U+" + c.ToString("X4"))) + " in the app menu's copy.");

            var samples = new[]
            {
                default(LinkSnapshot), // gateway down, 키움 unknown
                new LinkSnapshot(true, false, null, null, false, null), // preview
                new LinkSnapshot(false, true, null, null, false, null), // connecting
                live, // connected, oldest live heartbeat
                new LinkSnapshot(false, true, null, "SYNTHETIC", false, 1d), // 키움 down
            };
            var dockCorners = new Vector3[4];
            dock.Canvas.GetWorldCorners(dockCorners);
            var scratch = EditorSceneManager.NewPreviewScene();
            try
            {
                var host = new GameObject("Validation host");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(host, scratch);
                var open = Object.Instantiate(menu.gameObject, host.transform, true).GetComponent<AppMenu>(); // keeps the saved pose
                var card = open.Canvas;
                var corners = new Vector3[4];
                foreach (var sample in samples)
                {
                    open.Show(sample);
                    if (!open.IsOpen) throw new BuildFailedException("The app menu did not open.");
                    foreach (var text in card.GetComponentsInChildren<TMP_Text>(false))
                    {
                        text.ForceMeshUpdate();
                        if (text.textWrappingMode != TextWrappingModes.NoWrap) continue; // the hints wrap: their height is checked below
                        if (text.preferredWidth > text.rectTransform.rect.width + 1e-3f)
                            throw new BuildFailedException("App menu text \"" + text.text + "\" is " + text.preferredWidth.ToString("0.#") +
                                " mm wide, over its " + text.rectTransform.rect.width.ToString("0.#") + " mm row.");
                    }
                    foreach (var hintCopy in new[] { AppMenu.QuitHintText, AppMenu.SystemHintText })
                    {
                        var hints = card.GetComponentsInChildren<TMP_Text>(false).Where(t => t.text == hintCopy).ToArray();
                        if (hints.Length != 1 || hints[0].GetComponentInParent<Button>() != null)
                            throw new BuildFailedException("The open app menu must show the hint \"" + hintCopy + "\" once, outside any button.");
                        var hint = hints[0];
                        hint.ForceMeshUpdate();
                        var box = hint.rectTransform.rect;
                        if (hint.fontSize < HoloStyle.MinText - 1e-3f)
                            throw new BuildFailedException("App menu hint \"" + hintCopy + "\" is " + hint.fontSize.ToString("0.#") + " mm, under the " + HoloStyle.MinText.ToString("0.#") + " mm text minimum.");
                        if (hint.isTextTruncated || hint.textInfo.characterCount != hintCopy.Length)
                            throw new BuildFailedException("App menu hint \"" + hintCopy + "\" is truncated (" + hint.textInfo.characterCount + " of " + hintCopy.Length + " characters, truncated=" + hint.isTextTruncated + ", overflow=" + hint.overflowMode + ", " + hint.textInfo.lineCount + " lines, font " + hint.fontSize + ", box " + box.width + " x " + box.height + ", preferred height " + hint.preferredHeight + ").");
                        if (hint.textBounds.size.y > box.height + 1e-3f || hint.preferredHeight > box.height + 1e-3f)
                            throw new BuildFailedException("App menu hint \"" + hintCopy + "\" is " + hint.preferredHeight.ToString("0.#") + " mm tall (" +
                                hint.textInfo.lineCount + " lines), over its " + box.height.ToString("0.#") + " mm box.");
                    }
                    var buttons = card.GetComponentsInChildren<Button>(false);
                    if (buttons.Length != 3 || !buttons.Contains(open.RecenterButton) || !buttons.Contains(open.ResetButton) || !buttons.Contains(open.QuitButton))
                        throw new BuildFailedException("The open app menu must show exactly 정면으로, 기본 배치로 and 앱 종료.");
                    foreach (var b in buttons)
                    {
                        var r = (RectTransform)b.transform;
                        if (r.rect.width < 55f - 1e-3f || r.rect.height < 55f - 1e-3f)
                            throw new BuildFailedException("App menu button " + b.name + " is " + r.rect.width.ToString("0.#") + " × " +
                                r.rect.height.ToString("0.#") + ", under 55 mm.");
                        if (b.GetComponent<ButtonFeedback>() == null) throw new BuildFailedException("App menu button " + b.name + " has no press feedback.");
                        r.GetWorldCorners(corners);
                        foreach (var c in corners)
                        {
                            var local = card.InverseTransformPoint(c);
                            if (!card.rect.Contains(local)) throw new BuildFailedException("App menu button " + b.name + " reaches outside the card.");
                        }
                    }
                    // The ray-grab strip: centred at the card's top, GrabStripWidthMm wide, GrabStripDepthMm deep inside the card
                    // (its overhang above the top edge holds no card content). No button may reach into it.
                    var stripW = HoloStyle.GrabStripWidthMm(AppMenu.WidthMm);
                    foreach (var b in buttons)
                    {
                        ((RectTransform)b.transform).GetWorldCorners(corners);
                        float left = float.MaxValue, right = float.MinValue, top = float.MinValue;
                        foreach (var c in corners)
                        {
                            var local = card.InverseTransformPoint(c); // card mm, origin at the bottom-right pivot
                            left = Mathf.Min(left, local.x); right = Mathf.Max(right, local.x); top = Mathf.Max(top, local.y);
                        }
                        if (left < -(AppMenu.WidthMm - stripW) * .5f - 1e-3f && right > -(AppMenu.WidthMm + stripW) * .5f + 1e-3f &&
                            top > AppMenu.HeightMm - HoloStyle.GrabStripDepthMm + 1e-3f)
                            throw new BuildFailedException("A menu button sits under the ray-grab strip.");
                    }
                    card.GetWorldCorners(corners);
                    if (corners[0].x < dockCorners[2].x && corners[2].x > dockCorners[0].x &&
                        corners[0].y < dockCorners[2].y && corners[2].y > dockCorners[0].y)
                        throw new BuildFailedException("The open app menu overlaps the dock.");
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scratch); }
        }

        /// <summary>The menu root grabs like a panel: a Grabbable with a GrabFreeTransformer on a kinematic Rigidbody, the ray-grab
        /// surfaces use the top-strip collider only (centred at the card's top, as wide as <see cref="HoloStyle.GrabStripWidthMm"/>),
        /// and every grab part is saved inactive with the card closed.</summary>
        private static void ValidateMenuGrab(AppMenu menu)
        {
            var root = menu.gameObject;
            var body = root.GetComponent<Rigidbody>();
            if (root.GetComponent<Grabbable>() == null || root.GetComponent<GrabFreeTransformer>() == null || body == null || !body.isKinematic)
                throw new BuildFailedException("The app menu root needs a Grabbable, a GrabFreeTransformer and a kinematic Rigidbody.");
            if (root.GetComponent<Collider>() != null)
                throw new BuildFailedException("The app menu root must have no Collider of its own (a stray SDK-generated one catches mouse and hand grabs while the card is closed).");
            foreach (var collider in root.GetComponentsInChildren<Collider>(false))
                if (collider.enabled)
                    throw new BuildFailedException("The saved (closed) app menu has an active collider: " + collider.name + " (" + collider.GetType().Name +
                        "). Every collider must sit under the card canvas or inside a grab part, both inactive while closed.");
            var so = new SerializedObject(menu);
            var strip = so.FindProperty("_grabStrip").objectReferenceValue as BoxCollider;
            if (so.FindProperty("_grabbable").objectReferenceValue != root.GetComponent<Grabbable>() || strip == null ||
                so.FindProperty("_grabBody").objectReferenceValue == null || so.FindProperty("_grabMark").objectReferenceValue == null)
                throw new BuildFailedException("The app menu's grab parts are not bound.");
            var surfaces = root.GetComponentsInChildren<ColliderSurface>(true);
            if (surfaces.Length == 0) throw new BuildFailedException("The app menu has no ray-grab surface.");
            foreach (var surface in surfaces)
                if (new SerializedObject(surface).FindProperty("_collider").objectReferenceValue != strip)
                    throw new BuildFailedException("The app menu's ray-grab surfaces must use the top strip collider only.");
            var overhang = HoloStyle.GrabStripOverhangFor(AppMenu.Scale) * .001f;
            var depth = HoloStyle.GrabStripDepthMm * .001f + overhang;
            var top = AppMenu.HeightMm * .001f;
            if (Mathf.Abs(strip.size.x - HoloStyle.GrabStripWidthMm(AppMenu.WidthMm) * .001f) > 1e-5f || Mathf.Abs(strip.size.y - depth) > 1e-5f ||
                Mathf.Abs(strip.center.x + AppMenu.WidthMm * .0005f) > 1e-5f || Mathf.Abs(strip.center.y - (top + overhang - depth * .5f)) > 1e-5f)
                throw new BuildFailedException("The app menu's ray-grab strip is not centred at the card's top at the HoloStyle width.");
            var bodyCollider = (BoxCollider)so.FindProperty("_grabBody").objectReferenceValue;
            var bodyNear = bodyCollider.center.z - bodyCollider.size.z * .5f;
            if (bodyCollider.transform.parent != root.transform || bodyNear < -1e-5f)
                throw new BuildFailedException("The app menu's grab body must sit at or behind the canvas plane (near face z " + bodyNear * 1000f +
                    " mm), like a panel's, so the canvas buttons are the nearer hit and a hand grab never lands in front of one.");
            foreach (var hit in menu.Canvas.GetComponentsInChildren<BoxCollider>(true))
            {
                var near = menu.Canvas.InverseTransformPoint(hit.transform.TransformPoint(hit.center - new Vector3(0f, 0f, hit.size.z * .5f))).z;
                if (near < -2f)
                    throw new BuildFailedException("The app menu's collider " + hit.name + " sits " + (-near) + " mm in front of the canvas (2 mm at most).");
            }
            var parts = so.FindProperty("_grabParts");
            if (parts.arraySize == 0) throw new BuildFailedException("The app menu has no grab parts.");
            var listed = false;
            for (var i = 0; i < parts.arraySize; i++)
            {
                var part = parts.GetArrayElementAtIndex(i).objectReferenceValue as GameObject;
                if (part == null || part.activeSelf) throw new BuildFailedException("The app menu's grab parts must be saved inactive.");
                if (part == strip.gameObject) listed = true;
            }
            if (!listed) throw new BuildFailedException("The ray-grab strip is not one of the menu's grab parts.");
        }

        /// <summary>
        /// Code points in <paramref name="text"/> the font cannot draw. The project font is dynamic and saved with an empty
        /// atlas (glyphs are added at runtime from its source font file), so its source file is what is asked, read through
        /// the font engine without adding anything to the asset.
        /// </summary>
        private static uint[] MissingGlyphs(TMP_FontAsset font, string text)
        {
            if (font.sourceFontFile == null) throw new BuildFailedException("Project font " + font.name + " has no source font file.");
            FontEngine.InitializeFontEngine();
            if (FontEngine.LoadFontFace(font.sourceFontFile) != FontEngineError.Success)
                throw new BuildFailedException("Could not load the source font file of " + font.name + ".");
            var missing = new System.Collections.Generic.List<uint>();
            for (var i = 0; i < text.Length; i++)
            {
                uint cp = text[i];
                if (char.IsHighSurrogate(text, i) && i + 1 < text.Length && char.IsLowSurrogate(text, i + 1)) cp = (uint)char.ConvertToUtf32(text[i], text[++i]);
                if (cp < 0x20 || missing.Contains(cp)) continue; // line breaks are layout, not glyphs
                if (!FontEngine.TryGetGlyphIndex(cp, out var glyph) || glyph == 0) missing.Add(cp);
            }
            return missing.ToArray();
        }

        /// <summary>The focus guard is on the workspace, and the workspace holds every poke, ray and grab interactor object
        /// of the rig (and nothing else) to switch off while the system menu has input focus.</summary>
        private static void ValidateFocus(OVRCameraRig rig)
        {
            var workspace = Object.FindFirstObjectByType<SpreadWorkspace>();
            var guards = Object.FindObjectsByType<FocusGuard>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (guards.Length != 1 || guards[0].Workspace != workspace || !guards[0].enabled || !guards[0].gameObject.activeInHierarchy)
                throw new BuildFailedException("Expected one enabled FocusGuard bound to the workspace.");
            if (!GrabInteractors(rig).Any()) throw new BuildFailedException("The rig has no grab interactor.");
            var list = new SerializedObject(workspace).FindProperty("_interactors");
            if (list == null || !list.isArray || list.arraySize == 0) throw new BuildFailedException("The workspace has no rig interactors to switch off.");
            var bound = Enumerable.Range(0, list.arraySize).Select(i => list.GetArrayElementAtIndex(i).objectReferenceValue as GameObject).ToArray();
            foreach (var go in bound)
                if (go == null || !go.transform.IsChildOf(rig.transform))
                    throw new BuildFailedException("Every workspace interactor entry must be an object under the rig.");
            var want = RigInteractors(rig);
            if (bound.Length != want.Length || want.Any(go => !bound.Contains(go)))
                throw new BuildFailedException("The workspace must hold the rig's poke, ray and grab interactors (" + want.Length + "), found " + bound.Length + ".");
        }

        /// <summary>
        /// Press targets and the muted text colour. The saved scene is checked as it is (close button and handle on every
        /// panel), then each panel's content is copied into a scratch preview scene (the saved scene is never touched) and
        /// laid out at its default, smallest and largest size with synthetic views (the order panel idle and in preflight),
        /// because most buttons are placed, and watchlist rows created, only on render. Every active Button there is at
        /// least 55 canvas mm a side on the eye plane, 32 on the hand plane (drawn at 0.7×), none reaches into the resize
        /// handle's inner 27.5 mm square at the bottom-right corner, and none overlaps the top-centre ray-grab strip.
        /// </summary>
        private static void ValidateTargets(SpreadPanel[] panels)
        {
            var muted = (Color32)HoloStyle.Muted;
            if (muted.r != 0x86 || muted.g != 0xBA || muted.b != 0xC6 || muted.a != 0xFF)
                throw new BuildFailedException("Muted text must be #86BAC6 (contrast over bright passthrough).");
            if (!Mathf.Approximately(SpreadPanel.HandleHitSize * 1000f * .5f, HoloStyle.HandleClearMm) ||
                !Mathf.Approximately(SpreadPanel.HandleMarkSize, 0.034f) || !Mathf.Approximately(SpreadPanel.HandleHitSize, 0.055f))
                throw new BuildFailedException("Resize handle: 34 mm mark, 55 mm grab square, 27.5 mm button clearance.");
            var defaults = SpreadLayout.TraderDefault();
            foreach (var panel in panels)
            {
                var close = panel.Content.CloseButton;
                if (close == null || close.GetComponent<ButtonFeedback>() == null)
                    throw new BuildFailedException(panel.name + " has no close button.");
                var closeRect = (RectTransform)close.transform;
                var glyph = close.GetComponentInChildren<TMP_Text>(true);
                if (closeRect.sizeDelta.x < HoloPanel.CloseSize || closeRect.sizeDelta.y < HoloPanel.CloseSize ||
                    closeRect.anchorMin != Vector2.one || closeRect.anchorMax != Vector2.one || glyph == null || glyph.text != "\u00D7")
                    throw new BuildFailedException(panel.name + " close button must be a 55 mm × in the top-right corner.");
                var hit = panel.Handle.GetComponent<BoxCollider>();
                if (hit == null || Mathf.Abs(hit.size.x - SpreadPanel.HandleHitSize) > 1e-5f || Mathf.Abs(hit.size.y - SpreadPanel.HandleHitSize) > 1e-5f ||
                    hit.center != Vector3.zero)
                    throw new BuildFailedException(panel.name + " resize handle must grab a 55 mm square centred on the corner.");
                var size = HoloStyle.SizeFor(defaults[panel.Id]) * .001f;
                var corner = new Vector3(size.x * .5f, -size.y * .5f);
                if (Vector2.Distance(panel.Handle.localPosition, corner) > 1e-5f)
                    throw new BuildFailedException(panel.name + " resize handle is not on the bottom-right corner.");
                var spinHit = panel.SpinHandle.GetComponent<BoxCollider>();
                if (spinHit == null || Mathf.Abs(spinHit.size.x - SpreadPanel.HandleHitSize) > 1e-5f || Mathf.Abs(spinHit.size.y - SpreadPanel.HandleHitSize) > 1e-5f ||
                    spinHit.center != Vector3.zero)
                    throw new BuildFailedException(panel.name + " spin handle must grab a 55 mm square centred on the handle.");
                var spinSign = panel.SpinHandle.localPosition.y < 0f ? -1f : 1f;
                var spinRight = panel.SpinHandle.localPosition.x > 1e-5f;
                SpinSide(panel.Id, defaults[panel.Id], out var wantBelow, out var wantRight);
                if ((spinSign < 0f) != wantBelow || spinRight != wantRight)
                    throw new BuildFailedException(panel.name + " spin handle is on the wrong side for its default neighbours.");
                var planeScale = SpreadLayout.ScaleFor(defaults[panel.Id].Plane);
                var spinHalf = SpreadPanel.HandleHitSize * .5f / planeScale; // panel space; the handle is drawn at 1 / scale
                if ((panel.SpinHandle.localScale - Vector3.one / planeScale).sqrMagnitude > 1e-8f)
                    throw new BuildFailedException(panel.name + " spin handle must be drawn at 1 / plane scale (55 mm in the world).");
                var spinAt = SpreadPanel.SpinHandleOffset(size.x, size.y, wantBelow, wantRight, planeScale);
                if (Vector3.Distance(panel.SpinHandle.localPosition, new Vector3(spinAt.x, spinAt.y, -.004f)) > 1e-5f)
                    throw new BuildFailedException(panel.name + " spin handle is not where SpinHandleOffset puts it.");
                if (Mathf.Abs(panel.SpinHandle.localPosition.x - size.x * .5f) < SpreadPanel.HandleHitSize * .5f + spinHalf &&
                    Mathf.Abs(panel.SpinHandle.localPosition.y + size.y * .5f) < SpreadPanel.HandleHitSize * .5f + spinHalf)
                    throw new BuildFailedException(panel.name + " spin handle grab square overlaps the corner handle.");
                if (Mathf.Abs(spinHit.size.z - .02f) > 1e-5f)
                    throw new BuildFailedException(panel.name + " spin handle collider depth must be 0.02.");
                if (defaults[panel.Id].Plane == SpatialTrading.Domain.Plane.Eye && SpinSquareHitsOthers(panel.Id, defaults[panel.Id], wantBelow, wantRight))
                    throw new BuildFailedException(panel.name + " spin handle grab square overlaps another default panel or the dock.");
                var spinMark = panel.SpinHandle.Find("Spin mark");
                if (spinMark == null || spinMark.GetComponent<Canvas>() == null || spinMark.GetComponentInChildren<SpinHandleGraphic>(true) == null)
                    throw new BuildFailedException(panel.name + " has no spin mark canvas with a SpinHandleGraphic.");
                var overhang = HoloStyle.GrabStripOverhangFor(planeScale) * .001f;
                if (spinSign > 0f && panel.SpinHandle.localPosition.y - spinHalf <= size.y * .5f + overhang)
                    throw new BuildFailedException(panel.name + " spin handle grab square overlaps the ray-grab strip.");
                var strip = panel.GetComponentsInChildren<BoxCollider>(true).FirstOrDefault(c => c.name == "Grab bar");
                var stripDepth = HoloStyle.GrabStripDepthMm * .001f + overhang;
                if (Mathf.Abs(stripDepth * planeScale - (HoloStyle.GrabStripDepthMm + HoloStyle.GrabStripOverhangMm) * .001f) > 1e-5f)
                    throw new BuildFailedException(panel.name + " ray-grab strip is shorter in the world than on an eye-plane panel.");
                if (strip == null || Mathf.Abs(strip.size.x - HoloStyle.GrabStripWidthMm(size.x * 1000f) * .001f) > 1e-5f ||
                    Mathf.Abs(strip.size.y - stripDepth) > 1e-5f ||
                    Mathf.Abs(strip.center.y - (size.y * .5f + overhang - stripDepth * .5f)) > 1e-5f ||
                    Mathf.Abs(strip.center.x) > 1e-5f)
                    throw new BuildFailedException(panel.name + " ray-grab strip does not match its HoloStyle footprint.");
            }

            var scratch = EditorSceneManager.NewPreviewScene();
            try
            {
                foreach (var panel in panels)
                {
                    var sized = SpreadLayout.TraderDefault();
                    foreach (PanelId other in Enum.GetValues(typeof(PanelId))) if (other != panel.Id) sized.Dismiss(other);
                    if (sized.IsDismissed(panel.Id)) sized.Float(panel.Id, defaults[panel.Id].Plane); // the article: floated, as at runtime
                    var rects = new[] { defaults[panel.Id], sized.Resize(panel.Id, 1, 1), sized.Resize(panel.Id, 99, 99) };
                    foreach (var rect in rects)
                        foreach (var preflight in panel.Id == PanelId.Order ? new[] { false, true } : new[] { false })
                        {
                            // Under a world-space canvas, as in the scene: TMP lays text out (and counts the article's pages)
                            // only inside a Canvas.
                            var host = new GameObject("Validation canvas", typeof(RectTransform), typeof(Canvas));
                            host.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
                            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(host, scratch);
                            var copy = Object.Instantiate(panel.Content.gameObject, host.transform, false);
                            try
                            {
                                var content = copy.GetComponent<HoloPanel>();
                                RenderSample(content, rect, preflight);
                                CheckTargets(panel.name + " at " + rect + (preflight ? " (preflight)" : ""), content, rect);
                            }
                            finally { Object.DestroyImmediate(host); }
                        }
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scratch); }
        }

        /// <summary>Draws a panel copy with synthetic views (labelled SYNTHETIC; nothing is sent anywhere).</summary>
        private static void RenderSample(HoloPanel content, PanelRect rect, bool preflight)
        {
            var samsung = TraderCatalog.Samsung;
            InstrumentRef ByCode(string code) => TraderCatalog.Charts.First(i => i.Code == code);
            switch (content)
            {
                case WatchlistPanel watchlist:
                    watchlist.Render(WatchlistView.From(TraderCatalog.Charts, code => PreviewMarketData.Candles(ByCode(code)),
                        code => PreviewMarketData.Quote(ByCode(code)), _ => "KRX", _ => "KRX", samsung), rect);
                    break;
                case ChartPanel chart:
                {
                    var series = PreviewMarketData.Candles(samsung);
                    chart.Render(ChartHeaderView.From(samsung, series, PreviewMarketData.Quote(samsung), ChartPanel.Daily, "KRX", "KRX"),
                        series.Value, ChartPanel.Daily, rect);
                    break;
                }
                case OrderBookPanel book:
                    book.Render(OrderBookView.From(PreviewMarketData.Book(samsung), PreviewMarketData.Quote(samsung),
                        SpreadLayout.BookDepthFor(rect), samsung, "KRX"), rect);
                    break;
                case NewsPanel news:
                {
                    // A synthetic feed with more items than fit (ids and urls, one filing), so every row button is laid out.
                    var rows = NewsPanel.RowsFor(rect);
                    var feed = SampleNews(samsung.Code, rows + 2);
                    news.Render(NewsView.Rank(feed, samsung.Code, DateTimeOffset.UtcNow, rows), NewsView.Status(feed), rect);
                    var shown = news.GetComponentsInChildren<Button>(false).Count(b => b.name == "News row");
                    if (shown != rows)
                        throw new BuildFailedException("The sample news must show " + rows + " row buttons at " + rect + "; found " + shown + ".");
                    break;
                }
                case BalancePanel balance:
                    balance.Render(BalanceView.From(null), rect);
                    break;
                case OrderPanel order:
                {
                    var ticket = new OrderTicket();
                    ticket.Select(samsung, TradingSession.KrxRegular);
                    var book = PreviewMarketData.Book(samsung);
                    var quote = PreviewMarketData.Quote(samsung);
                    OrderPreview preview = null;
                    if (preflight && !ticket.TryPrepare(book.Value.Asks[0].Price, quote.Value.LastPrice, out preview))
                        throw new BuildFailedException("Could not lay out the order preview card for validation.");
                    order.Render(OrderView.From(ticket, book, TradingSession.KrxRegular, quote), rect, preview);
                    break;
                }
                case ArticlePanel article:
                {
                    article.Show(SampleArticle(), rect);
                    if (!article.PageButtonsShown || article.PageCount < 2)
                        throw new BuildFailedException("The sample article must lay out as two or more pages at " + rect + " so the pager is checked.");
                    break;
                }
                default: throw new BuildFailedException("No sample render for " + content.GetType().Name);
            }
        }

        /// <summary>A synthetic news feed (SYNTHETIC origin; never fetched or shown in the app): <paramref name="count"/> items
        /// with article ids and urls, the second one a filing.</summary>
        private static Observation<NewsFeed> SampleNews(string code, int count)
        {
            var now = DateTimeOffset.UtcNow;
            var items = Enumerable.Range(0, count).Select(i => i == 1
                ? new NewsItem(true, "DART", "SYNTHETIC 검증용 공시: 주요사항보고서", now.AddMinutes(-i), new[] { code }, "주요사항보고서",
                    i.ToString("x16"), "https://dart.fss.or.kr/dsaf001/main.do?rcpNo=00000000000000")
                : new NewsItem(false, i % 2 == 0 ? "연합뉴스" : "한국경제", "SYNTHETIC 검증용 헤드라인 " + i + ": 반도체 업황 회복 기대에 외국인 순매수 이어져",
                    now.AddMinutes(-i), new[] { code }, null, i.ToString("x16"), "https://www.yna.co.kr/view/AKR00000000000000")).ToArray();
            return new Observation<NewsFeed>(new NewsFeed(items), DataState.Delayed, DataOrigin.Synthetic, now);
        }

        /// <summary>A synthetic article long enough to page at every size (SYNTHETIC; never fetched or shown in the app).</summary>
        private static ArticleDocument SampleArticle()
        {
            const string paragraph = "SYNTHETIC 검증용 본문입니다. 삼성전자가 반도체 업황 회복 기대 속에 장 초반 강세를 보이고 있으며, " +
                "외국인과 기관의 순매수가 이어지는 가운데 거래량도 평소보다 크게 늘었습니다.";
            var paragraphs = Enumerable.Repeat(paragraph, 12).ToArray();
            return new ArticleDocument("validate-sample", false, "연합뉴스", "SYNTHETIC 검증용 기사 제목: 패널 레이아웃과 페이지 넘김 점검",
                DateTimeOffset.UtcNow, "https://www.yna.co.kr/view/AKR00000000000000", null, paragraphs, ArticleState.Live);
        }

        private static void CheckTargets(string where, HoloPanel content, PanelRect rect)
        {
            var eye = rect.Plane == SpatialTrading.Domain.Plane.Eye;
            var minimum = eye ? 55f : 32f;
            var size = HoloStyle.SizeFor(rect);
            var root = (RectTransform)content.transform;
            var bounds = root.rect;
            var corners = new Vector3[4];
            var buttons = content.GetComponentsInChildren<Button>(false);
            if (!buttons.Contains(content.CloseButton)) throw new BuildFailedException(where + ": the close button is not shown.");
            foreach (var b in buttons)
            {
                var r = (RectTransform)b.transform;
                if (r.rect.width < minimum - 1e-3f || r.rect.height < minimum - 1e-3f)
                    throw new BuildFailedException(where + ": button " + b.name + " is " + r.rect.width.ToString("0.#") + " × " +
                        r.rect.height.ToString("0.#") + ", under " + minimum + " mm.");
                r.GetWorldCorners(corners);
                float left = float.MaxValue, right = float.MinValue, bottom = float.MaxValue, top = float.MinValue;
                foreach (var c in corners)
                {
                    var local = root.InverseTransformPoint(c);
                    left = Mathf.Min(left, local.x - bounds.xMin);
                    right = Mathf.Max(right, local.x - bounds.xMin);
                    bottom = Mathf.Min(bottom, local.y - bounds.yMin); // from the panel's bottom edge
                    top = Mathf.Max(top, local.y - bounds.yMin);
                }
                var stripW = HoloStyle.GrabStripWidthMm(size.x);
                if (left < (size.x + stripW) / 2f - 1e-3f && right > (size.x - stripW) / 2f + 1e-3f &&
                    top > size.y - HoloStyle.GrabStripDepthMm + 1e-3f)
                    throw new BuildFailedException(where + ": button " + b.name + " overlaps the ray-grab strip.");
                if (right > size.x - HoloStyle.HandleClearMm + 1e-3f && bottom < HoloStyle.HandleClearMm - 1e-3f)
                    throw new BuildFailedException(where + ": button " + b.name + " reaches into the resize handle's corner square.");
            }
        }

        /// <summary>
        /// The generated panel sits at its default rect: authoring-head offset = <see cref="SpreadWorkspace.LocalCenter"/>,
        /// canvas size = cells × 50 mm, scale = the plane's (hand 0.7), depth 1.10 m (eye) or 0.45 m (hand), and the content
        /// type matches the id.
        /// </summary>
        private static void ValidateDefaultPlacement(SpreadPanel panel, PanelRect rect)
        {
            var offset = panel.transform.position - AuthoringHead;
            if ((offset - SpreadWorkspace.LocalCenter(rect)).sqrMagnitude > 1e-8f)
                throw new BuildFailedException(panel.name + " is not at its default rect " + rect + ".");
            var eye = rect.Plane == SpatialTrading.Domain.Plane.Eye;
            var depth = eye ? 1.10f : 0.45f;
            if (Mathf.Abs(offset.z - depth) > 1e-4f)
                throw new BuildFailedException(panel.name + " should sit " + depth.ToString("0.00") + " m ahead; found " + offset.z.ToString("0.000") + " m.");
            // The runtime re-applies SpreadLayout.ScaleFor on every Place, so check both the scene and the rule.
            var scale = eye ? 1f : 0.7f;
            if ((panel.transform.localScale - Vector3.one * scale).sqrMagnitude > 1e-8f || !Mathf.Approximately(SpreadLayout.ScaleFor(rect.Plane), scale))
                throw new BuildFailedException(panel.name + " should have scale " + scale + "; found " + panel.transform.localScale.x + ".");
            var canvas = (RectTransform)panel.GetComponentInChildren<Canvas>(true).transform;
            if (canvas.sizeDelta != HoloStyle.SizeFor(rect))
                throw new BuildFailedException(panel.name + " canvas is not " + rect.Width + " × " + rect.Height + " cells.");
            var kind = panel.Id == PanelId.Watchlist ? typeof(WatchlistPanel) : panel.Id == PanelId.Chart ? typeof(ChartPanel)
                : panel.Id == PanelId.OrderBook ? typeof(OrderBookPanel) : panel.Id == PanelId.News ? typeof(NewsPanel)
                : panel.Id == PanelId.Balance ? typeof(BalancePanel) : panel.Id == PanelId.Article ? typeof(ArticlePanel) : typeof(OrderPanel);
            if (panel.Content.GetType() != kind)
                throw new BuildFailedException(panel.name + " carries " + panel.Content.GetType().Name + ", expected " + kind.Name + ".");
        }

        /// <summary>Pitch and roll are exactly zero (yaw is free).</summary>
        private static bool Flat(Quaternion rotation)
        {
            var e = rotation.eulerAngles;
            return Mathf.Abs(Mathf.DeltaAngle(0f, e.x)) < 1e-3f && Mathf.Abs(Mathf.DeltaAngle(0f, e.z)) < 1e-3f;
        }

        private static void EnsureFont()
        {
            Directory.CreateDirectory(Generated);
            AssetDatabase.Refresh();
            if (Resources.Load<TMP_Settings>("TMP Settings") == null)
                throw new BuildFailedException("TMP Essential Resources settings were not imported.");
            const string fontPath = Generated + "/NotoSansKR.asset";
            _font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(fontPath);
            if (_font != null) return;
            var source = AssetDatabase.LoadAssetAtPath<Font>("Assets/SpatialTrading/Fonts/NotoSansKR-Regular.otf");
            if (source == null) throw new BuildFailedException("Korean font source missing.");
            _font = TMP_FontAsset.CreateFontAsset(source, 48, 6, GlyphRenderMode.SDFAA, 2048, 2048, AtlasPopulationMode.Dynamic, true);
            _font.name = "NotoSansKR Shell";
            AssetDatabase.CreateAsset(_font, fontPath);
            AssetDatabase.AddObjectToAsset(_font.material, _font);
            foreach (var atlas in _font.atlasTextures) AssetDatabase.AddObjectToAsset(atlas, _font);
            AssetDatabase.SaveAssets();
        }

        [MenuItem("Spatial Trading/4. Build Quest APK")]
        public static void Build()
        {
            Validate();
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new BuildFailedException("Switch to Android before building (CLI: -buildTarget Android).");
            const string output = "Builds/Android/SpatialTrading-Shell.apk";
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath }, locationPathName = output,
                target = BuildTarget.Android, options = BuildOptions.Development
            });
            if (report.summary.result != BuildResult.Succeeded) throw new BuildFailedException("Quest APK build failed: " + report.summary.result);
            Debug.Log("[M1] APK built: " + output + ". Quest device acceptance remains required.");
        }
    }
}