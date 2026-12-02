# 패널 자유 배치 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 스프레드 패널을 놓은 자리에 그대로 두고 사용자를 향해 돌게 한다. 격자 스냅과 겹침 거부는 이동에서 빠지고, 기본 배치·복원·크기 한도는 그대로다.

**Architecture:** 엔진 없는 도메인(`SpreadLayout`)이 패널별 "떠 있음(floating)" 상태를 들고, 떠 있는 패널은 겹침 검사와 격자 위치에서 빠진다. 거리 제한·머리 향하기 yaw·평면 판정은 엔진 없는 `FreePlacement` 정적 함수(float 인자, `FlickDetector`와 같은 방식)로 두어 dotnet과 Unity EditMode 양쪽에서 테스트한다. `SpreadWorkspace`가 떠 있는 패널의 자세(작업공간 기준 위치 + yaw)를 들고 배치에 쓰고, `SpreadPanel`은 잡은 동안 머리를 향한다.

**Tech Stack:** Unity 6 C#, Meta XR SDK, NUnit (dotnet `tests/Domain` + Unity EditMode).

**Spec:** `docs/superpowers/specs/2026-12-02-free-panel-placement-design.md` (상위: `2026-10-28-trader-spread-design.md`, `2026-11-05-spread-comfort-design.md`)

## Global Constraints

- 패널은 yaw만 돈다. pitch·roll은 0이다.
- 놓는 거리: 머리에서 수평 거리 **0.40 m** 미만이나 **3.0 m** 초과면 머리→놓은 지점의 수평 방향을 따라 그 범위 안으로 당긴다. 높이(y)는 건드리지 않는다.
- 배율: 머리에서 수평 거리 **0.775 m** 미만이면 `Plane.Hand`(0.7배), 아니면 `Plane.Eye`(1배). 0.775 = (`SpreadWorkspace.EyeDistance` 1.10 + `HandDistance` 0.45) / 2.
- 겹침은 허용한다. 떠 있는 패널은 다른 패널의 격자 배치를 막지 않고, 다른 패널에도 막히지 않는다.
- 위치는 저장하지 않는다. 앱을 켜면 `SpreadLayout.TraderDefault()` 배치로 시작한다.
- 독 복원과 "기본 배치로"는 떠 있음을 지우고 기본 칸·기본 크기로 돌린다.
- 주문 안전장치는 그대로다. `/v1/orders`는 404로 남고, "확인"은 아무것도 보내지 않는다. 주문 패널 dismiss 시 티켓 취소도 그대로다.
- `Domain/`과 `Tests/EditMode/`의 파일은 `UnityEngine`을 참조하지 않는다. dotnet `tests/Domain`이 둘을 그대로 컴파일한다.
- 커밋은 경로를 지정해 stage한다. 커밋 메시지 끝에 `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`를 붙인다.
- Unity 배치 명령(`scripts/unity.sh test|validate|scene|build`)은 Unity 에디터 GUI가 떠 있으면 실패한다. 실패하면 에디터를 직접 닫지 말고 controller에 보고한다.

## Review Focus

1. **놓은 지점이 머리 바로 위나 아래(수평 거리 ≈ 0)** → 패널이 NaN 회전이나 0 길이 방향 없이 작업공간 정면 0.40 m에 놓인다. Task 1 `ClampAtHeadUsesFallbackYaw`, `FacingAtHeadUsesFallback`.
2. **떠 있는 패널이 차지했던 격자 칸에 다른 패널을 떨어뜨림** → 다른 패널이 밀려나지 않고 원하는 칸에 놓인다. Task 2 `FloatingPanelDoesNotBlockGridDrop`.
3. **떠 있는 패널 크기 조절이 다른 패널과 겹침** → 거부되지 않고 요청 크기(한도 안)로 바뀐다. Task 2 `FloatingResizeIgnoresOverlapButKeepsLimits`.
4. **떠 있는 패널을 X로 닫고 독에서 복원** → 기본 칸으로 돌아오고 더는 떠 있지 않다. Task 2 `RestoreClearsFloating`. 런타임 쪽은 Task 3 수동 확인 3번이다.
5. **트래킹 원점 변경(재중심)** → 떠 있는 패널이 원점과 함께 옮겨 가고, 기본 칸으로 튀지 않는다. Task 3 수동 확인 4번(`PlaceAll`이 자세를 쓰는지)이다.

---

### Task 1: `FreePlacement` 자세 계산

**Files:**
- Create: `quest/Assets/SpatialTrading/Domain/FreePlacement.cs` (+ Unity `.meta`: 기존 Domain 파일의 `.meta`를 본떠 새 GUID로 만든다)
- Test: `quest/Assets/SpatialTrading/Tests/EditMode/FreePlacementTests.cs` (+ `.meta`)

**Interfaces:**
- Produces (namespace `SpatialTrading.Domain`):
  - `public static class FreePlacement`
  - `public const float MinDistance = 0.40f; public const float MaxDistance = 3.0f; public const float HandPlaneWithin = 0.775f;`
  - `public static (float x, float z) ClampDistance(float headX, float headZ, float x, float z, float fallbackYawDeg)`: 수평 거리를 [Min, Max]로 맞춘 (x, z). 수평 거리 < 1e-3이면 fallback yaw 방향으로 MinDistance 지점.
  - `public static float FacingYawDeg(float headX, float headZ, float x, float z, float fallbackYawDeg)`: 패널 정면(+z)이 머리에서 패널 쪽을 가리키는 yaw. Unity 규약(0° = +z, 90° = +x, `atan2(dx, dz)`), 범위 (−180, 180]. 수평 거리 < 1e-3이면 fallback.
  - `public static Plane PlaneFor(float headX, float headZ, float x, float z)`: 수평 거리 < `HandPlaneWithin`이면 `Plane.Hand`, 아니면 `Plane.Eye`.

- [ ] **Step 1: 실패하는 테스트 작성** (`FreePlacementTests`, 허용 오차 1e-4)

```csharp
[Test] public void ClampPullsTooCloseOutToMin()   { var p = FreePlacement.ClampDistance(0,0, 0,0.2f, 0); Assert.That(p.x, Is.EqualTo(0f).Within(1e-4)); Assert.That(p.z, Is.EqualTo(0.4f).Within(1e-4)); }
[Test] public void ClampPullsTooFarInToMax()      { var p = FreePlacement.ClampDistance(1,1, 1,6, 0);   Assert.That(p.z, Is.EqualTo(4f).Within(1e-4)); Assert.That(p.x, Is.EqualTo(1f).Within(1e-4)); }
[Test] public void ClampLeavesInRangeAlone()      { var p = FreePlacement.ClampDistance(0,0, -1.2f,0.5f, 0); Assert.That(p.x, Is.EqualTo(-1.2f).Within(1e-4)); Assert.That(p.z, Is.EqualTo(0.5f).Within(1e-4)); }
[Test] public void ClampAtHeadUsesFallbackYaw()   { var p = FreePlacement.ClampDistance(0,0, 0,0, 90); Assert.That(p.x, Is.EqualTo(0.4f).Within(1e-4)); Assert.That(p.z, Is.EqualTo(0f).Within(1e-4)); }
[Test] public void FacingPointsAwayFromHead()     { Assert.That(FreePlacement.FacingYawDeg(0,0, 1,0, 0), Is.EqualTo(90f).Within(1e-3)); Assert.That(FreePlacement.FacingYawDeg(0,0, 0,-1, 0), Is.EqualTo(180f).Within(1e-3)); Assert.That(FreePlacement.FacingYawDeg(0,0, 0,2, 45), Is.EqualTo(0f).Within(1e-3)); }
[Test] public void FacingAtHeadUsesFallback()     { Assert.That(FreePlacement.FacingYawDeg(0,0, 0,0, 30), Is.EqualTo(30f).Within(1e-3)); }
[Test] public void PlaneByHorizontalDistance()    { Assert.That(FreePlacement.PlaneFor(0,0, 0,0.5f), Is.EqualTo(Plane.Hand)); Assert.That(FreePlacement.PlaneFor(0,0, 0,0.775f), Is.EqualTo(Plane.Eye)); Assert.That(FreePlacement.PlaneFor(0,0, -1.1f,0), Is.EqualTo(Plane.Eye)); }
```

- [ ] **Step 2: 실패 확인**

Run: `scripts/test_domain.sh`
Expected: 컴파일 실패, `FreePlacement` 없음.

- [ ] **Step 3: `Domain/FreePlacement.cs` 구현** (위 Interfaces 그대로, `System.MathF`만 사용)

- [ ] **Step 4: 통과 확인**

Run: `scripts/test_domain.sh`
Expected: 전부 PASS (기존 테스트 포함).

- [ ] **Step 5: 커밋**

```bash
git add quest/Assets/SpatialTrading/Domain/FreePlacement.cs quest/Assets/SpatialTrading/Domain/FreePlacement.cs.meta quest/Assets/SpatialTrading/Tests/EditMode/FreePlacementTests.cs quest/Assets/SpatialTrading/Tests/EditMode/FreePlacementTests.cs.meta
git commit -m "Add free-placement pose math: distance clamp, face-the-head yaw, plane by distance"
```

---

### Task 2: `SpreadLayout`의 떠 있는 패널

**Files:**
- Modify: `quest/Assets/SpatialTrading/Domain/SpreadLayout.cs` (`Drop` 100행, `Resize` 109행, `Restore` 120행, `Reset` 130행, `Blocked` 169행)
- Test: `quest/Assets/SpatialTrading/Tests/EditMode/SpreadLayoutTests.cs`

**Interfaces:**
- Produces:
  - `public bool IsFloating(PanelId id)`
  - `public PanelRect Float(PanelId id, Plane plane)`: 떠 있음으로 표시하고 `new PanelRect(plane, cur.X, cur.Y, cur.Width, cur.Height)`를 저장·반환한다. 크기는 바꾸지 않는다. 떠 있는 패널의 X·Y는 의미가 없다.
  - `Blocked`는 떠 있는 패널을 건너뛴다.
  - `Resize`: 떠 있는 패널이면 `Limits`로만 자르고 위치·겹침 검사 없이 저장한다. 아니면 지금 그대로다.
  - `Drop`·`Restore`·`Reset`은 해당 패널(또는 전부)의 떠 있음을 지운다.

- [ ] **Step 1: 실패하는 테스트 작성** (기본 배치 값: OrderBook `Eye(1,-7,7,11)`, News `Eye(8,-7,5,11)`, Order `Hand(-2,-3,9,6)`, Chart `Eye(-7,-2,8,6)`)

```csharp
[Test] public void FloatSetsPlaneKeepsSize()
{ var l = SpreadLayout.TraderDefault(); var r = l.Float(PanelId.Order, Plane.Eye);
  Assert.That(r.Plane, Is.EqualTo(Plane.Eye)); Assert.That((r.Width, r.Height), Is.EqualTo((9, 6)));
  Assert.That(l.IsFloating(PanelId.Order), Is.True); Assert.That(l[PanelId.Order], Is.EqualTo(r)); }

[Test] public void FloatingPanelDoesNotBlockGridDrop()
{ var l = SpreadLayout.TraderDefault(); l.Float(PanelId.OrderBook, Plane.Eye);
  // News centre on the OrderBook's default cells (x 1..7, y -7..3): x = (1 + 5/2)·0.05, y = (-7 + 11/2)·0.05
  var r = l.Drop(PanelId.News, Plane.Eye, 0.175f, -0.075f);
  Assert.That(r, Is.EqualTo(new PanelRect(Plane.Eye, 1, -7, 5, 11))); }

[Test] public void FloatingResizeIgnoresOverlapButKeepsLimits()
{ var l = SpreadLayout.TraderDefault(); l.Float(PanelId.Chart, Plane.Eye);
  Assert.That(l.Resize(PanelId.Chart, 16, 10).Width, Is.EqualTo(16));
  Assert.That(l.Resize(PanelId.Chart, 40, 40), Is.EqualTo(new PanelRect(Plane.Eye, -7, -2, 16, 10))); }

[Test] public void RestoreClearsFloating()
{ var l = SpreadLayout.TraderDefault(); l.Float(PanelId.Order, Plane.Eye); l.Dismiss(PanelId.Order);
  Assert.That(l.Restore(PanelId.Order), Is.EqualTo(new PanelRect(Plane.Hand, -2, -3, 9, 6)));
  Assert.That(l.IsFloating(PanelId.Order), Is.False); }

[Test] public void ResetAndGridDropClearFloating()
{ var l = SpreadLayout.TraderDefault(); l.Float(PanelId.Chart, Plane.Hand); l.Float(PanelId.News, Plane.Eye);
  l.Drop(PanelId.News, Plane.Eye, 0.52f, -0.04f); Assert.That(l.IsFloating(PanelId.News), Is.False);
  l.Reset(); Assert.That(l.IsFloating(PanelId.Chart), Is.False); Assert.That(l[PanelId.Chart], Is.EqualTo(new PanelRect(Plane.Eye, -7, -2, 8, 6))); }
```

- [ ] **Step 2: 실패 확인** — `scripts/test_domain.sh`, `Float`/`IsFloating` 없음으로 컴파일 실패.
- [ ] **Step 3: 구현** (위 Interfaces. `HashSet<PanelId> floating` 한 개.)
- [ ] **Step 4: 통과 확인** — `scripts/test_domain.sh` 전부 PASS. 기존 `DropSnapsToNearestCell` 등 격자 테스트도 그대로 통과해야 한다.
- [ ] **Step 5: 커밋**

```bash
git add quest/Assets/SpatialTrading/Domain/SpreadLayout.cs quest/Assets/SpatialTrading/Tests/EditMode/SpreadLayoutTests.cs
git commit -m "Let spread panels float off the grid: no overlap block, free resize within limits"
```

---

### Task 3: 작업공간과 패널이 자유 자세를 쓴다

**Files:**
- Modify: `quest/Assets/SpatialTrading/Runtime/Spread/SpreadWorkspace.cs` (`Drop`, `Resize`, `Dismiss(PanelId)`, `Restore`, `Reset`, `PlaceAll`, `Apply`, 클래스 요약 주석)
- Modify: `quest/Assets/SpatialTrading/Runtime/Spread/SpreadPanel.cs:273` (잡은 동안 회전)

**Interfaces:**
- Consumes: Task 1 `FreePlacement.*`, Task 2 `SpreadLayout.Float/IsFloating`
- Produces:
  - `SpreadWorkspace`에 `private readonly Dictionary<PanelId, (Vector3 local, float yawDeg)> _free`를 둔다. 위치는 작업공간 기준이고, yaw는 원점 yaw 기준 상대값이다.
  - `public void PoseFor(PanelId id, out Vector3 position, out Quaternion rotation)`: 떠 있으면 `_originPosition + _originRotation * local`, `_originRotation * Quaternion.Euler(0, yawDeg, 0)`. 아니면 `WorldCenter(_layout[id])`, `_originRotation`. `PlaceAll`, `Apply`, `Restore`, `Reset`의 모든 `panel.Place(...)` 호출이 이것을 쓴다.
  - `public PanelRect Drop(PanelId id, Vector3 world)`: 시그니처는 그대로다. 머리 = `_head != null ? _head.position : _originPosition`, fallback yaw = 원점 yaw.
    1. `ClampDistance`로 x·z를 맞춘다. y는 유지.
    2. `PlaneFor`로 평면을 정해 `_layout.Float(id, plane)`.
    3. `FacingYawDeg`로 yaw를 구해 원점 기준 상대값으로 `_free[id]`에 저장한다.
    4. `Apply(id, true)`.
  - `Resize`: 떠 있는 패널이면 `_layout.Resize` 후 자기 평면에서 왼쪽 위 모서리를 고정한다. 크기 변화 (Δw, Δh) 칸에 대해 `local += yawRot * new Vector3(Δw·cell/2, −Δh·cell/2, 0)`이고, `cell = SpreadLayout.CellMetersFor(r.Plane)`, `yawRot = Quaternion.Euler(0, yawDeg, 0)`이다. 격자 `Drop` 재호출은 하지 않는다. 떠 있지 않으면 지금 그대로다.
  - `Restore`, `Reset`: 해당(또는 전부) `_free` 항목을 지운다.
  - `Dismiss(PanelId id)`(방향 없는 오버로드): 떠 있으면 `_free[id].local.x` 부호로 좌우를 고른다.
  - `SpreadPanel.LateUpdate`에서 `_moving` 중 회전: `_workspace.Head`가 있으면 `Quaternion.Euler(0, FreePlacement.FacingYawDeg(head.x, head.z, p.x, p.z, _workspace.Rotation.eulerAngles.y), 0)`, 없으면 지금처럼 `_workspace.Rotation`이다. 같은 줄의 주석도 바꾼다.
- 결정: 놓을 때 회전은 애니메이션하지 않는다. 잡는 동안 이미 머리를 향하고 있어서 놓는 순간 차이가 거의 없다. 겹침 z-fighting 처리는 하지 않는다(spec §6, 빌더 재량).

- [ ] **Step 1: 구현** (위 Interfaces)
- [ ] **Step 2: 컴파일과 테스트**

Run: `scripts/test_domain.sh && scripts/unity.sh test`
Expected: 둘 다 PASS. Unity는 `artifacts/.../editmode.xml`에 실패 0건.

- [ ] **Step 3: 씬 검증**

Run: `scripts/unity.sh validate`
Expected: 종료 코드 0. 기본 배치만 검사하므로 그대로 통과해야 한다. 실패하면 메시지를 보고하고, 자유 배치와 무관한 검사는 바꾸지 않는다.

- [ ] **Step 4: 수동 확인 (Mac 에디터 마우스 대체 경로 또는 Meta XR Simulator)**

controller가 수행하거나 사용자에게 요청한다. 결과는 scratchpad에만 남긴다.
1. 호가 패널을 오른쪽 뒤쪽으로 끌어 놓으면 그 자리에 남고 카메라 쪽을 향한다.
2. 뉴스를 호가와 겹치게 놓아도 튀어나가지 않는다.
3. 주문 패널을 X로 닫고 독에서 복원하면 기본 칸(손 평면)으로 돌아온다. "기본 배치로"를 누르면 전부 기본 배치로 돌아온다.
4. 패널 하나를 옮겨 둔 뒤 카메라를 옮기고 `SpreadWorkspace.Recenter()`를 부른다(R 키는 Reset이라 쓰지 않는다). 옮긴 패널이 기본 칸으로 튀지 않고 원점과 같은 상대 위치로 따라간다.

- [ ] **Step 5: 커밋**

```bash
git add quest/Assets/SpatialTrading/Runtime/Spread/SpreadWorkspace.cs quest/Assets/SpatialTrading/Runtime/Spread/SpreadPanel.cs
git commit -m "Drop spread panels where they are released, facing the wearer"
```

---

### Task 4: 문서

**Files:**
- Modify: `docs/INTERACTION_MODEL.md` (30행 "Six flat panels sit on a grid…", 34행 Move 행, 58행 "it snaps in about 0.12 s")
- Modify: `docs/superpowers/specs/2026-11-05-spread-comfort-design.md`, `2026-10-28-trader-spread-design.md`: 맨 위 "격자 스냅"을 언급하는 곳에 한 줄 "이동 스냅은 [자유 배치](2026-12-02-free-panel-placement-design.md)로 대체됨"을 단다. 본문은 고치지 않는다.

**Interfaces:** 없음.

- [ ] **Step 1: 고칠 문구**
  - **Move 행:** "Grab the top bar or body; on release the panel stays where it is, turned to face you (yaw only). 0.40–3.0 m from the head; nearer than 0.775 m it shows at 0.7×. Panels may overlap."
  - **30행:** 기본 배치는 여전히 격자이고, 옮긴 패널은 격자를 떠난다는 문장을 덧붙인다.
  - **58행:** 같은 뜻으로 바꾼다.
  - **Resize 행:** 그대로 둔다.
- [ ] **Step 2: 확인**

Run: `grep -n "snaps to the grid\|snaps in about" docs/INTERACTION_MODEL.md`
Expected: 이동 관련 줄은 없음. 크기 조절의 "snaps on release"는 남아도 된다.

- [ ] **Step 3: 커밋**

```bash
git add docs/INTERACTION_MODEL.md docs/superpowers/specs/2026-11-05-spread-comfort-design.md docs/superpowers/specs/2026-10-28-trader-spread-design.md
git commit -m "Document free panel placement"
```
