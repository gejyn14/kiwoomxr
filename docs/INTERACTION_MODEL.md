# Interaction and component model

Status: Milestone 0 design. Comfort, readability, tracking and performance require actual Quest 3 testing.

## Spatial experience

Passthrough MR is primary. Build for a seated user with relaxed shoulders and supported elbows. Place frequent controls near chest/lower visual-field height, within comfortable reach, and offer a single recenter control. Avoid head-locked surfaces that follow every movement. Use world-stable placement with explicit recentering; prevent clipping into the user, desk and neighboring controls.

Use a prominent chart surface, a shallow order-book depth view, a compact position summary and a two-instrument comparison view. Each has a purpose and independent lifecycle. Do not reproduce a desktop title-bar/window grid or a dense HTS table. Names, numbers and freshness labels must remain readable over passthrough. Use text plus shape for BUY/SELL and connection status; color alone is insufficient.

Starting usability hypotheses, not Meta standards or verified outcomes: near controls around 0.45–0.70 m from the seated user, chart around 0.8–1.2 m, primary button targets at least about 4 cm wide in near space, adjustable scale and left/right-handed placement. Validate per-user reach, occlusion and angular readability on-device before freezing dimensions. Resize changes information density/layout within bounds; never shrink text into illegibility.

## Input behavior

| Intent | Hand interaction | Controller fallback | Action boundary |
| --- | --- | --- | --- |
| Select/open/compare | Near direct poke/touch; far hand ray plus pinch | Ray plus deliberate trigger activation | Same typed Action |
| Move component | Standard Meta grab on a separate handle | Standard grab/select handle | Presentation transform only |
| Resize | Standard supported grab/transform handles, bounded | Same handles through controller | Presentation size only |
| Search / quantity entry | Voice or large constrained selectors | Same selectors; keyboard only when needed | Resolve/validate before Action |
| Cancel draft | Large explicit CANCEL control; voice action may cancel if supported later | Trigger on CANCEL | `CANCEL_ORDER_DRAFT` |
| Confirm real order | Deliberate near confirmation interaction after structured review | Deliberate controller press-and-hold after review | Restricted `CONFIRM_ORDER` |

Use Meta Interaction SDK primitives; do not add bespoke hand gestures. Hover, gaze/head direction, ray intersection, pinch used to grab, and incidental touches never count as order confirmation. Route a single completed activation to the dispatcher; prevent simultaneous hand/controller callbacks from creating duplicate actions. Switching input devices cancels any hold/armed confirmation and requires release before restarting.

Quest 3 eye tracking is not an input capability. “Selected visual context” means explicit hand/controller component selection, not inferred eye fixation. Hand-tracking loss shows a clear fallback cue and exposes controller operation. Do not combine UI activation hit regions with grab/resize handles.

## Trader spread workspace (current scene)

`TraderSpread` replaces the Focus picker. Six flat panels start on a grid in two planes within about ±30° of straight ahead (a panel the user moves leaves the grid and stays where it is released): 관심종목 (watchlist: 키움증권, 삼성전자, SK하이닉스, 코스피, each with price, 전일대비, a status label and a 20-day mini chart), one big chart for the selected instrument (1D / 4H), 잔고, 호가 and 뉴스 on the eye plane about 1.10 m ahead, and 주문 on a hand plane about 0.45 m ahead at 0.7× scale (the order panel is poked with a finger; the eye plane is read and ray-pointed). Grid panels stay upright and face straight ahead; a moved panel turns to you and tilts toward your eyes (up to 60°) unless you turned it by hand; roll is always 0. Gestures change presentation only and never touch order state, except that dismissing the order panel cancels a prepared ticket. The order panel's controls are the 유형 (order type) buttons, 매수 준비 and 확인; 확인 sends nothing, 매도 stays locked, and there is no 취소 button. Layout numbers are in the [comfort design](superpowers/specs/2026-11-05-spread-comfort-design.md).

| Intent | Hand / controller | Editor backup |
| --- | --- | --- |
| Move | Grab the top bar or body; on release the panel stays where it is, turned to face you (yaw only). 0.40–3.0 m from the head; nearer than 0.775 m it shows at 0.7×. Panels may overlap. Restore and 기본 배치로 put panels back on the grid | Mouse drag |
| Resize | Grab the corner handle (bottom-right, cyan; amber on the order panel; 55 mm grab area); size changes in whole grid cells and snaps on release (a moved panel keeps its top-left corner where it is). The chart's detail follows its size (line, candles, candles with axes) | Mouse drag on the handle |
| Rotate | Grab the round handle above the top edge and drag sideways: 0.5 m is one full turn, right turns clockwise seen from above; past 180° the back shows the panel mirrored. A turned panel stays upright and keeps its angle when moved; 기본 배치로 and restore undo it | Mouse drag on the handle |
| Dismiss | Press the × at the right end of the panel's top bar, or flick the panel (about 1.2 m/s over 0.15 m); both take the same path: it flies off and fades with a short whoosh | Click the × (the mouse hit-tests it), or a fast mouse drag |
| Restore | Press the panel's icon in the always-visible dock (a thin bar on the near hand plane, just left of the 주문창, so it can be poked; it grows to the left and 기본 배치로 and 메뉴 stay put; the same dock shows above the left palm) | Click the icon (dock buttons have colliders) |
| Reset | 기본 배치로 near the end of the dock (also in the menu) | `R`, or click it in the dock |
| Menu | The 메뉴 button at the dock's right end, the left controller's ≡ button, or (hand tracking) a left-hand palm pinch, which arrives as the same ≡ (`OVRInput.Button.Start`), opens a card above the fixed dock's 메뉴 button (the palm dock's 메뉴 opens the same card there; press again to close): the gateway and 키움 status lines, 정면으로 (recenter the spread ahead of you), 기본 배치로, and 앱 종료 (quits at once, no confirmation). Each action closes the menu. Grab it like a panel (by hand anywhere, by ray on its top strip) to move it; it stays there, facing you, and reopens there; 기본 배치로 puts it back above 메뉴. It has no × and cannot be flicked away. It shows how to reach Quest's own menu: the Meta button, or a right-hand palm pinch | `M`, or click 메뉴 and the menu's buttons (they have colliders) |
| System menu | The Meta button, or with hand tracking a right-hand palm pinch, opens the Quest system menu (a left-hand palm pinch opens the app menu instead): while it has focus the spread, the dock and the menu dim and ignore input (a panel grab in progress ends as a release would; the menu card instead snaps back to where it was, whatever the move) until you return; layout and the menu stay as they were | None (Quest only) |
| Select instrument | Poke or ray on a 관심종목 row; the big chart, 호가 and 주문 follow | `1`-`4` select 키움증권, 삼성전자, SK하이닉스, 코스피; click a row |
| Tap headline | Poke or ray on a 뉴스 row: the 기사 panel opens beside 뉴스 (same plane and angle; an open one keeps its place) and shows the article, a page at a time (◀ p/n ▶), or the filing's type line. 원문 열기 leaves the app for the browser at the original article. The 기사 panel has no dock or tray icon; ×, a flick or 기본 배치로 closes it | Click a row |

Every control has a target of at least 55 canvas mm on the eye plane, the dock and the menu (the dock and the menu sit on the 0.7x hand plane), and at least 32 canvas mm (about 22 mm physical, Meta's poke minimum) on the 0.7x hand plane (the Validate step checks both, for each panel on its default plane; a panel moved to the other plane is not re-checked). Every control also has a cyan hover glow and press feedback, and a short tick sound on a successful press. With hand tracking, turning the left palm up for 0.4 s shows the same dock above that hand (poke it with the right index finger); it hides 0.6 s after the palm turns away. Quest may briefly show its menu icon near the left hand; a left palm pinch is the app menu (≡), not the system menu. T or controller Y still pins it ahead of the head. Without an XR device the workspace follows the camera until it has held still for 10 frames or a drag starts, then pins once. After a Quest system recenter the existing tracking-origin listener places the spread in front of the headset again.

Editor keys: `R` reset layout, `M` open or close the menu, `1`-`4` select 관심종목 rows, `T` (and the controller Y button) pins the palm dock ahead of the head.

The mouse backup can press the dock's buttons, the menu's buttons (and dragging the menu card's background moves it) and select 관심종목 rows (they have colliders), but it still cannot press the other canvas buttons: 1D / 4H, the 유형 order type buttons, 매수 준비 and 확인. In an editor without the simulator those need the simulator's controller ray or a headset.

### Manual headset checks (not provable from the editor)

The spec's headset list ([comfort design §5](superpowers/specs/2026-11-05-spread-comfort-design.md)):

- Seated, press the 0.45 m order panel with a finger: is the arm comfortable?
- Over a bright presentation-room passthrough: is the text readable?
- Move panels quickly: is any panel thrown away by accident?
- After a system recenter (long press of the Meta button): does the spread return in front of you?

Also on the headset:

- Grab a panel's top bar or body, move it and release: it stays where you let go, turned to face you, and stays upright.
- Flick-throw a panel, and press its ×: both fly off, fade and whoosh. Close the order panel during a preview: the preview is cancelled.
- Drag the corner handle: the size changes in whole cells and snaps on release.
- The dock sits beside the 주문창 within finger reach. The dock stays visible; pressing an icon restores that panel; 기본 배치로 resets the layout.
- Left palm up shows the palm dock; its buttons, including 메뉴, work. Press each palm-dock button slowly; the dock neither moves nor hides mid-press.
- The dock's 메뉴 button, the left controller's ≡ and a left-hand palm pinch open and close the menu above that button; its status lines match the link; 정면으로, 기본 배치로 and 앱 종료 work and close it.
- Move the menu card, close and reopen it; it comes back where you left it. Pressing its buttons with the ray never grabs it.
- Open the Quest system menu (Meta button, or a right-hand palm pinch): the spread dims and nothing can be grabbed or pressed; back in the app, brightness and input return. Focusing another window or overlay while the headset session keeps input focus does not dim the spread.
- Poke and ray work on 1D / 4H, the 유형 buttons, 매수 준비, 확인 and 관심종목 row selection; the tick sounds on each press.
- During market hours: LIVE labels and book depth.

## Focus Mode (historical, retired)

> Historical: the Focus picker shell was retired on 2026-10-28 and replaced by the trader spread above. This section records the Milestone 0 design only; nothing in the current scene implements it.

Show one selected instrument, its quote, data age and the main chart. Start without book, position or compare. A reachable action strip opens secondary components on demand. Component additions are paced and spatially consistent; opening Position prompts account selection if none exists, without inventing balance data. Selection changes update `FollowSelectedInstrument` bindings; each component transitions through its own loading/live states.

## Workspace Mode

Users can add, remove, move and resize independent components where appropriate. A component binding is either `FollowSelectedInstrument` or `Pinned(InstrumentRef)` and is visibly labeled. Position also binds to the selected authorized account. Comparison binds to two explicit references. Pinned components do not silently change when the shared selection changes.

Persist only component kind, binding, period, transform and scale. Do not persist positions, balance, last-known price as truth, confirmation challenges or executable commands in layout. Closing a component releases its subscription reference; it never cancels an order. Failure to save/load Workspace cannot disable the Order controller.

## Trade Mode

Creating a real-order draft opens Trade Mode even if incomplete or policy-blocked. Dim unrelated surfaces and stop them intercepting input. Present the order at comfortable near reach, with all material fields visible together. Disable moving/resizing the confirmation surface while reviewing; restoring hand tracking or changing input modality resets the confirmation interaction. Manual cancel and order-status access remain available if a chart or workspace fails.

Render only structured server-returned draft data, with localized fixed labels:

```text
Account: safe account alias        Environment: REAL
Instrument: resolved Korean name and code
Side: BUY / SELL
Quantity: integer shares
Order type: MARKET / LIMIT
Limit price: explicit KRW value, or not applicable for MARKET
Venue: reviewed venue
Estimated value: deterministic calculation + basis/time, or unavailable
Safety bound: validated maximum basis, or a blocking reason
Draft revision / validation issues / source and data age

[ CANCEL ]                    [ CONFIRM ORDER ]
```

Do not ask Gemini to write this surface. Missing/ambiguous material fields display an incomplete state with disabled confirmation. An unavailable optional estimate is never zero; if its missing inputs also prevent maximum-value or cash validation, confirmation stays disabled. Do not replace requested MARKET with LIMIT to make validation pass.

Physical confirmation protocol:

1. Render the immutable current draft revision from the gateway. Request a review challenge only on the paired physical-device channel after the full review surface is shown.
2. Require all activators to be released before arming. Use a standard hold on the dedicated confirmation control; initial design target is 1.5 seconds with visible progress, subject to device usability validation. Hand confirmation is near/poke; far pinch alone cannot submit. Controller confirmation requires deliberate targeted press-and-hold, preserving fallback accessibility.
3. Leaving the target, tracking/focus loss, surface occlusion, app pause, input switch, draft/policy change or expiry resets the hold. No click-through from the action that created the draft.
4. On completion, emit one `CONFIRM_ORDER` with the reviewed revision, digest and challenge. Disable the control while the result is pending; never optimistically show an accepted/filled order.
5. Render authoritative order observations and unknown outcomes separately. Once submitting, CANCEL cannot pretend to undo the order. Initial scope has no broker cancel action; show that draft cancellation is no longer available.

The server validates all guards independently. The UI hold is deliberate intent evidence from the trusted client, not hardware attestation. Detailed limitations and replay prevention are in [ORDER_SAFETY.md](ORDER_SAFETY.md).

## Component contracts

Each component consists of an input binding, application controller, capability subscription and renderer. Common quality semantics are defined in [FINANCIAL_MODELS.md](FINANCIAL_MODELS.md). `DELAYED` is mandatory in addition to the loading/live/stale/disconnected/unavailable/error states. Every visible financial value carries its own source and age when components have mixed freshness.

| Component | Inputs | Data dependencies | Supported actions |
| --- | --- | --- | --- |
| `InstrumentSelectorComponent` | Search expression, optional market filter | Instrument lookup/search candidates | `SELECT_INSTRUMENT`, `CLOSE_COMPONENT` in Workspace |
| `ChartComponent` | Instrument binding, ChartPeriod, adjustment choice | CandleSeries and separately labeled quote | `CHANGE_PERIOD`, `COMPARE_INSTRUMENT`, `CLOSE_COMPONENT` |
| `OrderBookComponent` | Instrument binding, venue, depth view | OrderBookSnapshot/updates | `CREATE_ORDER_DRAFT` with explicit intended fields, `CLOSE_COMPONENT` |
| `PositionComponent` | Authorized account alias, instrument binding | Account positions, cash balance; buying power only through its capability | `OPEN_CHART`, `CREATE_ORDER_DRAFT`, `CLOSE_COMPONENT` |
| `CompareComponent` | Primary and comparison references, aligned period | Independent quotes/candles for both, aligned by explicit period and currency | `COMPARE_INSTRUMENT`, `CHANGE_PERIOD`, `CLOSE_COMPONENT` |
| `OrderComponent` | Draft/order reference, reviewed revision | DraftValidator results, buying power/position validation, authoritative order observations | `CREATE_ORDER_DRAFT`, `CANCEL_ORDER_DRAFT`, restricted `CONFIRM_ORDER` |

The OrderBook may propose a selected price but never silently assign quantity/side/account. Position shortcuts cannot infer “sell all” from cached shares. Compare does not use missing history as zero or imply unmatched dates are equivalent.

## Component state behavior

| Component | LOADING | LIVE | DELAYED | STALE | DISCONNECTED | UNAVAILABLE | ERROR |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Selector | Searching; cancel old search | Current complete candidates | Label catalog lag | Label old catalog; refresh before trade | Keep labeled prior candidates | No match/unsupported source explicitly | Search issue and safe retry |
| Chart | Placeholder, no fabricated candles | Valid candle series with period/as-of | Show known lag | Freeze and label old bars | Keep history with offline banner | Explain absent history/period | Local chart issue; other components work |
| OrderBook | Empty ladder placeholder | Valid per-side levels and age | Lag badge on levels | Freeze; disable price shortcut | Disconnected banner; no implied liquidity | Missing depth is not empty market | Parsing/subscription issue; resync |
| Position | Account-bound loading state | Verified holdings/balance snapshot | Label snapshot delay | Keep old data with warning; disable trade shortcuts | Reauth/reconnect cue | Missing account/data, never zero shares | Redacted account error |
| Compare | Independent progress for both | Both valid with individual times | Show which side lags | Mark affected side, no fresh comparison claim | Per-side connection status | Missing side/gap explicitly | A failed side does not overwrite the other |
| Order | Validating/preparing review | Draft eligible or current authoritative observation | Delayed evidence blocks new confirmation | Expire validation/challenge | Keep draft/order identity, disable new confirm | Explain missing field/policy/spec | Known pre-send failure or UNKNOWN outcome; never generic retry submission |

For Order, the financial quality indicator does not replace its lifecycle state. A `FILLED` observation may be old yet still describe a historical fill. A `READY_FOR_CONFIRMATION` draft can become invalid when its validation expires.

## Demo and device acceptance

| Demo | Acceptance evidence and milestone |
| --- | --- |
| A — Hand | Select Samsung Electronics; chart/book/position show the same selected identity with independent freshness. M2 market portion, M3 full flow. |
| B — Components | Move Chart, remove book, add Position, change selection; follow/pinned behavior and subscriptions are correct. M4. |
| C — Voice | “SK하이닉스 차트 보여줘” uses SELECT_INSTRUMENT and OPEN_CHART with the same result as manual interaction. M5. |
| D — Gemini | Samsung primary stays selected; comparison tool adds SK Hynix through COMPARE_INSTRUMENT. M5. |
| E — Multimodal | Explicitly select a chart; “이거 설명해줘” explains the selected snapshot without changing structured values. M6. |
| F — Real voice order | Voice creates a draft only when enabled; all field/policy checks pass; physical confirmation submits once; status comes from broker observations. M8, blocked until required specs/tests are complete. |

M1 device testing must cover seated reach, Korean text/numerals over light/dark passthrough, hands and controllers separately, rapid switching, tracking loss, occlusion, recenter, bounds on movement/resize, app pause and repeated activation. Record actual frame pacing, thermal behavior and interaction misses; do not treat Editor playback as device performance evidence. Synthetic content and simulated order states must carry visible labels and must never be presented as a real API integration.
