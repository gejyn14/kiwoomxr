# Movable Menu and Hints Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let people grab and move the app menu card like a panel, and show it where they last left it. Add two hint lines that tell people how to reach Quest's own menu.

**Architecture:** `AppMenu` gets the same grab setup as a panel body. Its root has a kinematic Rigidbody, BoxCollider, Grabbable, a ray grab on a top strip only, and a GrabFreeTransformer. All of it is switched off while the card is closed. On release, `AppMenu` raises `MoveEnded`. `SpreadWorkspace` then drops the card with the panel rules (`FreePlacement` clamp, facing yaw, tilt, plane scale) and remembers it relative to the workspace origin. `PlaceMenu` uses that pose when one exists; `Reset` clears it.

**Tech Stack:** Unity 6000.0.67f1, C#, Meta XR SDK 205 (Interaction SDK grab), NUnit EditMode tests.

**Spec:** `docs/superpowers/specs/2026-12-06-app-menu-design.md` §8 (§3 for the menu's contents)

## Global Constraints

- **Grabbing:** the same standard grab as a panel body. A hand can grab anywhere on the card. A ray grabs only on a centred top strip: `HoloStyle.GrabStripWidthMm(AppMenu.WidthMm)` wide, `HoloStyle.GrabStripDepthMm` deep plus overhang (`HoloStyle.GrabStripOverhangFor(scale)`). Show a visible grab mark like a panel's, using `GrabMarkWidthMm`, `GrabMarkHeightMm` and `GrabMarkAlpha`. No button may sit under the strip.
- **Release:**
  - Clamp the card with `FreePlacement.ClampDistance` (0.40–3.0 m from the head). It faces the head with `FacingYawDeg`, tilted by `TiltDeg`.
  - The plane is `FreePlacement.PlaneFor`: hand plane (nearer than 0.775 m) means scale `SpreadLayout.HandScale` (0.7), otherwise 1.
  - A release that moved less than `SpreadPanel.StillReleaseMeters` (0.03 m) leaves the card exactly as it was (no re-pose).
  - There is no flick and no dismiss.
- **Memory and reset:**
  - The card reopens at its last dropped pose, stored relative to the workspace origin (`_originPosition`/`_originRotation`), so 정면으로 carries it.
  - 기본 배치로 (`SpreadWorkspace.Reset`) clears the stored pose, and the card returns above the fixed dock's 메뉴.
  - The stored pose is not persisted across app runs.
- **Closed card:** all grab colliders and grab interactables are inactive, so no hand or ray can grab an invisible card.
- **Focus loss:** an ongoing menu grab ends as a release (`EndHolds`), with no flick.
- **Mouse fallback:** dragging the card's background collider moves the card. Release goes through the same drop path. A click without a drag (< `MouseClickPixels`) does nothing, as today.
- **Hint copy, exact:**
  - Right of 앱 종료, in the empty right half of that row: `종료 후 Meta 버튼으로 홈 메뉴`
  - One full-width line at the bottom of the card: `홈 · 시스템 메뉴: Meta 버튼 (또는 오른손 손바닥 핀치)`
  - Muted ink (`HoloStyle.Muted`, or the dimmer ink the status lines use for secondary text). Neither is a button.
  - `AppMenu.HeightMm` grows so both hints fit. Every text must fit its box and every glyph must be in the project font (existing validation).
- **Commands:**
  - `DOTNET=~/.dotnet/dotnet scripts/test_domain.sh`
  - `UNITY_EDITOR=/Users/yujin-an/Applications/UnityEditors/6000.0.67f1/Unity.app/Contents/MacOS/Unity scripts/unity.sh test|scene|validate|build`
  - The scene generator will not overwrite the scene. Move `TraderSpread.unity` aside (keep its `.meta`) before `scene`.
  - After a Unity run, `git checkout -- quest/Assets/Generated/NotoSansKR.asset`.
  - A "Timeout after 300 seconds" after "Build Finished, Result: Success" is benign.
- **Commits:** stage by explicit path; never stage `.claude/` or `.superpowers/`. Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

- **Ray pressing a menu button must not grab the card.** The ray grab is only on the top strip, and no button sits under it. Task 2's validator checks this. Task 1 covers the strip-only ray surface in `Menu_ray_grab_is_only_the_top_strip`.
- **A tap without moving must not re-pose the card.** Covered by `Menu_still_release_keeps_pose`.
- **Reopening after a move.** Covered by `Menu_reopens_where_it_was_dropped`. 정면으로 carries it and 기본 배치로 resets it, both covered by `Menu_reset_returns_above_the_dock_and_recenter_carries_it`.
- **A closed card cannot be grabbed.** Covered by `Closed_menu_has_no_live_grab`.
- **Focus loss mid-grab.** Covered by `Focus_lost_ends_a_menu_grab`.

---

### Task 1: Menu move and hints (runtime)

**Files:**
- Modify: `quest/Assets/SpatialTrading/Runtime/Components/AppMenu.cs`
- Modify: `quest/Assets/SpatialTrading/Runtime/Spread/SpreadWorkspace.cs`: `PlaceMenu`, `Reset`, `EndHolds`, a new `DropMenu`, and the mouse fallback
- Test: `quest/Assets/SpatialTrading/Tests/EditMode/AppMenuTests.cs`
- Only compile-minimal edits to `Editor/QuestShellProject.cs`, if needed. Task 2 builds the grab parts.

**Interfaces:**
- Produces, in `AppMenu`:
  - `public void ConfigureGrab(Grabbable grabbable, BoxCollider body, BoxCollider strip, GameObject[] grabParts, Graphic mark)`. The generator calls it; tests pass stand-ins. Grab parts are toggled active with the card in `Show`/`Hide`.
  - `public event Action<Vector3> MoveEnded`: the root world position on release, raised only when moved ≥ `SpreadPanel.StillReleaseMeters` since `BeginMove`.
  - `public bool BeginMove()` and `public void EndMove()`, called from the Grabbable pointer events (Select → Begin; Unselect and Cancel → End) and by the mouse path. `IsMoving` is read-only.
  - `public void Place(Vector3 bottomRight, Quaternion rotation, float scale)`. This replaces the 2-argument overload; the old callers pass `Scale`.
  - `public const float HeightMm`, grown to fit the hints. `QuitHintText` and `SystemHintText` (`public const string`) hold the exact copy above.
- Produces, in `SpreadWorkspace`:
  - `public void DropMenu(Vector3 world)`: the panel drop rules, stored relative to the origin, then `PlaceMenu`.
  - `public bool MenuMoved`: true while a dropped pose is stored.

- [ ] **Step 1: Write the failing tests** in `AppMenuTests.cs`, using the existing `Build()` fixture. Give it a grab stand-in: a `Grabbable` is optional, so tests drive `BeginMove`/`EndMove` directly.

```csharp
[Test] public void Menu_hints_have_exact_copy()
// AppMenu.QuitHintText == "종료 후 Meta 버튼으로 홈 메뉴";
// AppMenu.SystemHintText == "홈 · 시스템 메뉴: Meta 버튼 (또는 오른손 손바닥 핀치)";
// both TMP texts exist on the card with that text; the quit hint's rect is right of 앱 종료 in the same row;
// the system hint's bottom is inside the card; neither has a Button.

[Test] public void Menu_reopens_where_it_was_dropped()
// open; move the root 0.3 m right; EndMove → MoveEnded → DropMenu; close; open → card root at the dropped pose
// (within 1e-4 m), facing the head (yaw per FreePlacement.FacingYawDeg); Workspace.MenuMoved true.

[Test] public void Menu_still_release_keeps_pose()
// open; BeginMove; move 0.01 m; EndMove → no MoveEnded, MenuMoved false, card back above the 메뉴 button.

[Test] public void Menu_drop_follows_panel_distance_and_scale_rules()
// drop at 0.2 m from the head → clamped to 0.40 m, scale 0.7;
// drop at 1.2 m → scale 1;
// drop at 5 m → clamped to 3.0 m.

[Test] public void Menu_reset_returns_above_the_dock_and_recenter_carries_it()
// drop somewhere; Recenter with the head moved and turned → the card keeps its pose relative to the new origin;
// Reset → MenuMoved false and the card sits above the fixed dock's 메뉴 (same assertion as the existing placement test).

[Test] public void Closed_menu_has_no_live_grab()
// the grab parts passed to ConfigureGrab are inactive while closed, active while open.

[Test] public void Focus_lost_ends_a_menu_grab()
// open; BeginMove; SetInputFocus(false) → IsMoving false, no flick or dismiss, card still open.
```

`Menu_ray_grab_is_only_the_top_strip` belongs to Task 2's validator, because it needs the generated SDK parts.

- [ ] **Step 2: Run and confirm they fail.** `scripts/unity.sh test` should fail with compile errors on the new members.

- [ ] **Step 3: Implement.**
  - Build the hints in `AppMenu.Build`.
  - Add the grab wiring and the move begin/end with the stillness check.
  - In `SpreadWorkspace`:
    - add `DropMenu`, using a stored `(Vector3 local, float yawDeg, float pitchDeg, float scale)?`;
    - make `PlaceMenu` use the stored pose when set;
    - have `Reset` clear it;
    - have `EndHolds` call `_menu.EndMove()` without a drop when focus is lost (a cancelled grab leaves the card where it is, same as a still release);
    - add a mouse drag on `AppMenu`'s background collider (new `MouseDrag.Menu`), dragging in the card's plane and dropping through `DropMenu` on release.
  - Update the class summaries ("can be grabbed and moved; reopens where it was left").

- [ ] **Step 4: Run and confirm everything passes.** All EditMode tests pass, and the domain tests still pass (236).

- [ ] **Step 5: Commit**

```bash
git add quest/Assets/SpatialTrading/Runtime/Components/AppMenu.cs quest/Assets/SpatialTrading/Runtime/Spread/SpreadWorkspace.cs quest/Assets/SpatialTrading/Tests/EditMode/AppMenuTests.cs
git commit -m "Let the menu card be moved like a panel and show Quest menu hints"
```

(Also stage `Editor/QuestShellProject.cs` if you made a compile edit there.)

---

### Task 2: Generator, validation, docs

**Files:**
- Modify: `quest/Assets/SpatialTrading/Editor/QuestShellProject.cs`: `BuildMenu`, `ValidateMenu`
- Modify: `quest/Assets/SpatialTrading/Scenes/TraderSpread.unity` (regenerated, same guid)
- Modify: `docs/INTERACTION_MODEL.md`: the Menu row, the mouse sentence, the headset checks

**Interfaces:**
- Consumes: `AppMenu.ConfigureGrab(...)`, `AppMenu.HeightMm`, the hint constants, and `SpreadWorkspace.DropMenu`.

- [ ] **Step 1: Generator (`BuildMenu`).**
  - On the menu root, add a BoxCollider covering the card (its bottom-right pivot means centre `(-W/2, H/2)` mm), a Rigidbody, `QuickActionsAPI.AddGrabInteraction`, `QuickActionsAPI.AddRayGrabInteraction`, and `ConfigureGrab(root, body)`.
  - Add a top-strip collider ("Grab bar"), and inject it into every `ColliderSurface` of the ray grab, exactly as `BuildPanel` does.
  - Add a grab mark graphic on the card at the top centre.
  - Call `menu.ConfigureGrab(...)` with the created SDK grab interaction objects as grab parts, then save the card closed with those parts inactive.
  - Use `AddCanvasInteractions` for the canvas bindings, as today.

- [ ] **Step 2: Validation (`ValidateMenu`).**
  - The root has a Grabbable, a GrabFreeTransformer and a kinematic Rigidbody.
  - The ray-grab `ColliderSurface`s use the strip collider only.
  - The strip is centred at the card top, with width `GrabStripWidthMm(WidthMm)`.
  - No menu button rect overlaps the strip footprint. Fail with "A menu button sits under the ray-grab strip."
  - The grab parts are saved inactive.
  - Both hint texts exist with the exact copy and fit their boxes.
  - The existing glyph check covers the hint copy: add both strings to the copy it checks.

- [ ] **Step 3: Docs.** In `docs/INTERACTION_MODEL.md`:
  - The Menu row adds: "Grab it like a panel (by hand anywhere, by ray on its top strip) to move it; it stays there, facing you, and reopens there; 기본 배치로 puts it back above 메뉴. It has no × and cannot be flicked away. It shows how to reach Quest's own menu: the Meta button, or a right-hand palm pinch."
  - The mouse sentence adds: dragging the menu card's background moves it.
  - Add a headset check: "Move the menu card, close and reopen it; it comes back where you left it. Pressing its buttons with the ray never grabs it."

- [ ] **Step 4: Regenerate and verify.** Run `scene` (scene moved aside first), then `validate`, `test` and `build`.
  - Expect: the validate pass line, all tests passing, "Build Finished, Result: Success", and the scene guid unchanged.
  - Run `git checkout -- quest/Assets/Generated/NotoSansKR.asset` after each.

- [ ] **Step 5: Commit**

```bash
git add quest/Assets/SpatialTrading/Editor/QuestShellProject.cs quest/Assets/SpatialTrading/Scenes/TraderSpread.unity docs/INTERACTION_MODEL.md
git commit -m "Generate and validate the movable menu card with its grab strip and hints"
```
