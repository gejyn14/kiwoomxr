# 패널 돌리기와 자동 기울기 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 회전 손잡이로 패널을 세로축 기준 360° 돌리고, 돌리지 않은 떠 있는 패널은 위아래로도 눈을 향해 기울게 한다.

**Architecture:** 각도 계산(올려본 각, 끈 거리 → 회전각)은 엔진 없는 `FreePlacement`에 더해 dotnet으로 테스트한다. `SpreadWorkspace`의 자유 자세에 기울기와 "돌림" 여부를 더하고, `SpreadPanel`에 모서리 손잡이와 같은 모양의 회전 손잡이를 둔다. 씬 생성기가 손잡이를 만든다. 다만 씬 재생성과 검증은 Unity 라이선스가 돌아와야 할 수 있으므로, 런타임 코드는 손잡이가 없는(null) 씬에서도 안전해야 한다.

**Tech Stack:** Unity 6 C#, Meta Interaction SDK (Grabbable, GrabFreeTransformer), NUnit (dotnet `tests/Domain`).

**Spec:** `docs/superpowers/specs/2026-12-03-panel-spin-and-tilt-design.md` (상위: `2026-12-02-free-panel-placement-design.md`)

## Global Constraints

- 회전: 손잡이가 잡은 순간 패널 오른쪽(수평) 방향으로 움직인 거리 **0.5 m당 360°**. 오른쪽으로 끌면 yaw가 커진다(위에서 보아 시계 방향). 각도 스냅은 없다.
- 돌린 패널: pitch 0, 각도를 기억한다(옮겨도 유지). "기본 배치로"와 독 복원이 지운다.
- 자동 기울기: 돌리지 않은 떠 있는 패널만 적용한다. pitch = 머리 높이에서 패널 중심으로의 내려본 각(패널이 눈보다 아래면 +). **±60°**로 자른다. 격자(기본 배치) 패널은 pitch 0이다.
- roll은 항상 0이다.
- 뒷면은 따로 그리지 않는다. UI 기본 셰이더의 양면 렌더링으로 거울처럼 보인다.
- 회전 손잡이 위치는 패널 위 가장자리 중앙에서 **40 mm 위**다(잡기 영역 55 mm 정사각형이 잡기 띠의 8 mm 돌출을 피한다). 표시는 평소 흐리게, hover나 잡기 중 밝게 한다(`HoloStyle.GrabMarkAlpha` / `GrabMarkHoverAlpha`).
- 런타임은 회전 손잡이 참조가 null이어도 예외 없이 동작한다(씬 재생성 전).
- `Domain/`과 `Tests/EditMode/`는 `UnityEngine`을 참조하지 않는다.
- 주문 안전장치는 그대로다: 아무것도 주문을 보내지 않고, 주문 패널 dismiss는 티켓을 취소한다.
- 커밋: 경로를 지정해 stage하고, 메시지 끝에 `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. push하지 않는다. `.claude/`는 stage하지 않는다.
- 테스트: `DOTNET=~/.dotnet/dotnet scripts/test_domain.sh`. Unity: `UNITY_EDITOR=/Applications/Unity/Hub/Editor/6000.6.1f1/Unity.app/Contents/MacOS/Unity scripts/unity.sh <mode>`. 라이선스 때문에 exit 198이 나면 고치려 하지 말고 보고한다. Unity 프로세스를 죽이지 않는다.

## Review Focus

1. **회전 손잡이를 잡고 크게 돌리는 동안 손잡이가 패널의 자식이라 같이 돎** → 회전이 손잡이 시작 위치와 고정된 오른쪽 축 기준으로만 계산되어 되먹임 없이 매끄럽게 돈다. Task 2의 시작 시점 값 고정 규칙과 Task 4 수동 확인 1번.
2. **패널이 머리 바로 아래 0.40 m에 있음** → 기울기가 60°에서 멈추고 NaN이 없다. Task 1 `TiltClampsAtSixty`.
3. **돌린 패널을 다시 옮김** → 각도 유지, 나를 향해 돌지 않고 기울지도 않는다. Task 2 구현 규칙과 Task 4 수동 확인 2번.
4. **기운 패널 크기 조절** → 왼쪽 위 모서리가 기울어진 면 위에서 고정된다. Task 2 Resize 규칙.
5. **회전 손잡이가 없는 옛 씬** → 이동·크기 조절·닫기가 예전처럼 동작하고 NullReference가 없다. Task 2 null 가드.

---

### Task 1: 기울기와 회전 각도 계산

**Files:**
- Modify: `quest/Assets/SpatialTrading/Domain/FreePlacement.cs`
- Test: `quest/Assets/SpatialTrading/Tests/EditMode/FreePlacementTests.cs`

**Interfaces:**
- Produces (`SpatialTrading.Domain.FreePlacement`):
  - `public const float MaxTiltDeg = 60f; public const float SpinMetersPerTurn = 0.5f;`
  - `public static float TiltDeg(float headY, float panelY, float horizontalDistance)`: `atan2(headY − panelY, horizontalDistance)`를 도 단위로, [−60, 60]으로 자른다. 패널이 아래면 +이고, Unity Euler x와 같은 부호다(+는 앞으로 숙임).
  - `public static float SpinDeg(float dragMeters)`: `dragMeters / SpinMetersPerTurn * 360f`.

- [ ] **Step 1: 실패하는 테스트**

```csharp
[Test] public void TiltLooksDownAtLowPanel()  { Assert.That(FreePlacement.TiltDeg(1.6f, 1.1f, 0.5f), Is.EqualTo(45f).Within(1e-3)); }
[Test] public void TiltIsZeroAtEyeHeight()    { Assert.That(FreePlacement.TiltDeg(1.6f, 1.6f, 1.1f), Is.EqualTo(0f).Within(1e-4)); }
[Test] public void TiltLooksUpAtHighPanel()   { Assert.That(FreePlacement.TiltDeg(1.6f, 2.1f, 0.5f), Is.EqualTo(-45f).Within(1e-3)); }
[Test] public void TiltClampsAtSixty()        { Assert.That(FreePlacement.TiltDeg(1.6f, 0.2f, 0.4f), Is.EqualTo(60f).Within(1e-4)); Assert.That(FreePlacement.TiltDeg(1.6f, 1.6f, 0f), Is.EqualTo(0f).Within(1e-4)); Assert.That(FreePlacement.TiltDeg(1.6f, 3.6f, 0f), Is.EqualTo(-60f).Within(1e-4)); }
[Test] public void SpinHalfMetreIsOneTurn()   { Assert.That(FreePlacement.SpinDeg(0.5f), Is.EqualTo(360f).Within(1e-3)); Assert.That(FreePlacement.SpinDeg(-0.125f), Is.EqualTo(-90f).Within(1e-3)); }
```

- [ ] **Step 2:** `scripts/test_domain.sh`를 돌려 컴파일이 실패하는지 확인한다.
- [ ] **Step 3:** 구현한다(`MathF`만 사용).
- [ ] **Step 4:** `scripts/test_domain.sh`가 전부 PASS(200 + 5)인지 확인한다.
- [ ] **Step 5: 커밋** — `Add tilt-toward-eyes and drag-to-spin angles`

---

### Task 2: 런타임 회전과 기울기

**Files:**
- Modify: `quest/Assets/SpatialTrading/Runtime/Spread/SpreadWorkspace.cs`
- Modify: `quest/Assets/SpatialTrading/Runtime/Spread/SpreadPanel.cs`

**Interfaces:**
- Consumes: Task 1 `TiltDeg`, `SpinDeg`. 기존 `FacingYawDeg`, `ClampDistance`, `PlaneFor`, `SpreadLayout.Float/IsFloating`.
- Produces:
  - `SpreadWorkspace._free` 값이 `(Vector3 local, float yawDeg, float pitchDeg, bool spun)`이 된다. yaw는 원점 yaw 기준 상대값이다.
  - `PoseFor` 회전은 `_originRotation * Quaternion.Euler(pitchDeg, yawDeg, 0)`.
  - `Drop(PanelId id, Vector3 world)`:
    - 돌린 패널이면 거리 제한과 평면만 새로 정하고 yaw·pitch·spun은 유지한다(pitch 0).
    - 아니면 yaw = 머리 향하기, pitch = `TiltDeg(head.y, world.y, 제한 후 수평 거리)`, spun = false.
  - `public void SetSpin(PanelId id, float worldYawDeg)`: 패널을 떠 있게 하고(`_layout.Float(id, 현재 rect의 평면)`, 위치는 패널 현재 위치), yaw = 원점 기준 상대값, pitch = 0, spun = true. 그다음 `Apply(id, true)`.
  - `Resize`(떠 있는 패널): 왼쪽 위 고정 오프셋을 `Quaternion.Euler(pitchDeg, yawDeg, 0)`으로 돌린다.
  - `Reset`·`Restore`: 지금처럼 `_free`를 지운다(spun 포함).
  - `SpreadPanel`:
    - `[SerializeField] Transform _spinHandle; BoxCollider _spinCollider; Grabbable _spinGrabbable; CanvasGroup _spinFade;`
    - `ConfigureSpin(Transform handle, BoxCollider collider, Grabbable grabbable, CanvasGroup fade)`: `Configure`는 바꾸지 않고 따로 둔다.
    - `public bool IsSpinHandle(Collider c)`, `public bool BeginSpin()`, `public void EndSpin()`.
    - `public const float SpinHandleAboveMm = 40f;`
  - `BeginSpin`: 이동·크기 조절·비행 중이면 거부한다. 시작 시점의 손잡이 월드 위치, 패널의 수평 오른쪽 축, 시작 world yaw를 고정해 저장한다.
  - `LateUpdate` 회전 중: `drag = Vector3.Dot(handle.position − start, right)`, `transform.rotation = Quaternion.Euler(0, startYaw + SpinDeg(drag), 0)`. 손잡이 자체 회전은 패널 기준으로 되돌린다(크기 조절 손잡이와 같은 방식).
  - `EndSpin`: `_workspace.SetSpin(_id, transform.eulerAngles.y)`를 부르고 손잡이를 제자리(`ResetSpinHandle`)로 돌린다.
  - 이동 중 회전: 돌린 패널(`_workspace.IsSpun(_id)`, 새 public bool)이면 회전을 건드리지 않는다. 아니면 yaw를 머리 향하기로, pitch를 `TiltDeg`로 맞춘다(머리가 없으면 지금처럼 workspace 회전).
  - `ApplySize`에서 회전 손잡이 위치를 `(0, h/2 + SpinHandleAboveMm/1000, −0.004)`로 둔다(로컬, 패널 배율 전).
  - 회전 손잡이 hover·잡기에 따라 `_spinFade.alpha`를 `GrabMarkAlpha`/`GrabMarkHoverAlpha`로 바꾼다.
  - 모든 회전 손잡이 참조는 null이면 건너뛴다.
  - 마우스 대체 경로(`SpreadWorkspace.UpdateMouse`): `MouseDrag.Spin`을 더한다. `panel.IsSpinHandle(hit.collider)`이면 `BeginSpin` 후 기존 드래그 평면으로 손잡이를 끌고, 놓으면 `EndSpin`.

- [ ] **Step 1:** 위 Interfaces대로 구현한다.
- [ ] **Step 2:** `scripts/test_domain.sh`가 PASS하는지 확인한다. 이어서 `scripts/unity.sh test`를 돌린다(198이면 보고하고 코드를 읽어서 컴파일 여부를 점검한다).
- [ ] **Step 3: 커밋** — `Spin panels from a top handle and tilt free panels toward the eyes`

---

### Task 3: 씬 생성기와 검증

**Files:**
- Create: `quest/Assets/SpatialTrading/Runtime/Spread/SpinHandleGraphic.cs` (+ `.meta`, 새 GUID): `MaskableGraphic`. 원호 300°(두께 4 canvas mm, 바깥 지름 = rect 크기)와 끝의 작은 삼각 화살촉을 그린다. `CornerHandleGraphic.cs`를 본뜬다.
- Modify: `quest/Assets/SpatialTrading/Editor/QuestShellProject.cs` (`BuildPanel` 293–323행 근처, `Validate` 554–671행 근처)

**Interfaces:**
- Consumes: Task 2 `SpreadPanel.ConfigureSpin`, `SpinHandleAboveMm`, `HandleHitSize`(55 mm 정사각형 재사용).
- Produces: 패널마다 자식 "Spin handle"이 생긴다. 구성은 콜라이더(`HandleHitSize` 정사각형, 깊이 0.02), Rigidbody, `AddGrabInteraction`, `AddRayGrabInteraction`, `ConfigureGrab`, 그리고 "Spin mark" 캔버스(34 mm, `SpinHandleGraphic`, accent 색, `raycastTarget=false`, `CanvasGroup`)다.
- 검증 추가 항목:
  - 모든 패널에 회전 손잡이가 있고 Grabbable과 GrabFreeTransformer가 붙어 있다.
  - 콜라이더가 55 mm 정사각형이다.
  - 로컬 위치가 `(0, h/2 + 0.040, −0.004)`이다.
  - 잡기 영역 아래쪽(중심 − 27.5 mm)이 위 가장자리 + 잡기 띠 돌출 8 mm보다 위에 있다.
- `Flat` 검사와 기본 배치 검사는 그대로 둔다.

- [ ] **Step 1:** 구현한다.
- [ ] **Step 2:** 씬을 다시 생성한다. 기존 `quest/Assets/SpatialTrading/Scenes/TraderSpread.unity`와 `.meta`를 scratchpad의 `scene-backup-spin/`으로 옮긴 뒤 `scripts/unity.sh scene`, 이어서 `scripts/unity.sh validate`(exit 0)를 돌린다. 라이선스로 막히면 씬은 그대로 두고 BLOCKED(씬만)로 보고한다. 코드는 커밋한다.
- [ ] **Step 3: 커밋** — 코드와 (생성됐다면) 씬. `Build and validate the spin handle on every panel`

---

### Task 4: 문서와 확인

**Files:**
- Modify: `docs/INTERACTION_MODEL.md`: Rotate 행을 더한다("Grab the round handle above the top edge and drag sideways: 0.5 m is one full turn; the back shows the panel mirrored. A turned panel keeps its angle when moved; 기본 배치로 and restore undo it" | "Mouse drag on the handle"). "Panels never pitch or roll" 문장을 "Grid panels stay upright; a moved panel tilts toward your eyes (up to 60°) unless you turned it; roll is always 0"으로 바꾼다.
- Modify: `docs/superpowers/specs/2026-12-02-free-panel-placement-design.md`: 맨 위에 "돌리기와 기울기는 [후속 설계](2026-12-03-panel-spin-and-tilt-design.md)" 한 줄을 단다.

- [ ] **Step 1:** 문서를 고친다.
- [ ] **Step 2:** 수동 확인(controller, 헤드셋 또는 에디터):
  1. 손잡이로 한 바퀴 돌리면 매끄럽게 돌고 뒷면은 거울처럼 보인다.
  2. 돌린 패널을 옮기면 각도가 유지된다.
  3. 낮게 놓은 패널은 위로 젖혀진다.
  4. "기본 배치로"를 누르면 전부 똑바로 원래 자리로 돌아온다.
- [ ] **Step 3: 커밋** — `Document panel spin and tilt`
