# Spatial trading architecture

Milestone: **0 — architecture only**. Baseline: 2026-09-17.

This document defines the implementation boundaries and milestone gates for a seated Meta Quest 3 mixed-reality application. No Unity project, gateway, API integration or order submission is implemented at this milestone. No credentials were read or used. The repository initially contained only the API workbook. It was not a Git checkout at inspection time.

## Document contract

| Document | Owns |
| --- | --- |
| [INTERACTION_MODEL.md](INTERACTION_MODEL.md) | Spatial components, input behavior, Focus/Workspace/Trade modes, device acceptance |
| [ACTION_MODEL.md](ACTION_MODEL.md) | Typed actions, dispatch, interface provenance, Gemini tool allowlist |
| [FINANCIAL_MODELS.md](FINANCIAL_MODELS.md) | Financial capability contracts, data quality, units and identity |
| [ORDER_SAFETY.md](ORDER_SAFETY.md) | Draft/confirmation/execution state machine, deterministic safety gates |
| [KIWOOM_API_MAPPING.md](KIWOOM_API_MAPPING.md) | Repository-only brokerage evidence, exact fields and integration blockers |
| [FAILURE_MODEL.md](FAILURE_MODEL.md) | Failure behavior, recovery, observability and test matrix |

These are proposed application contracts, not claims about Kiwoom wire semantics. Only the API mapping may define Kiwoom URLs, API IDs, fields or state interpretations. `BLOCKED_BY_MISSING_SPEC` meant stopping the affected integration until an authoritative specification was added to this repository; it never prevented unrelated shell or architecture work. The gate was retired for market data on 2026-10-27 (kiwoom-cli documentation and implementation are accepted as evidence, see [MILESTONE_2.md](MILESTONE_2.md)); it still applies to order paths per [ORDER_SAFETY.md](ORDER_SAFETY.md).

## Architecture and dependency direction

```mermaid
flowchart TD
    I[Hand / Controller / UI / Voice / Gemini] --> A[Typed Actions]
    A --> C[Component controllers and application state]
    C --> F[Financial capabilities]
    F --> K[Kiwoom Adapter]
    K --> B[Kiwoom REST / WebSocket]
    G[Gemini Adapter] --> A
    G <--> M[Gemini API / Live API]
```

The component layer includes the Order application controller. It owns the draft/review lifecycle; its visual surface is a replaceable view. A renderer failure cannot become an order executor or silently cancel a submitted order.

```mermaid
flowchart LR
    subgraph Quest[Meta Quest 3]
        XR[OpenXR and Meta interactions] --> Actions[Action dispatcher]
        Actions --> Components[Spatial components]
        Components --> Client[Gateway client]
    end
    subgraph Gateway[Prototype Gateway: one modular monolith]
        API[Authenticated HTTPS / WebSocket] --> App[Action and capability services]
        App --> Orders[Order validator / executor]
        App --> Market[Market and account services]
        App --> AI[Gemini interface adapter]
        Orders --> Adapter[Kiwoom adapter]
        Market --> Adapter
        Orders --> Journal[Durable local order journal]
    end
    Client <--> API
    Adapter <--> KR[Kiwoom REST]
    Adapter <--> KW[Kiwoom WebSocket]
    AI <--> Gemini[Gemini API / Live API]
```

The order fast path is `physical confirmation → CONFIRM_ORDER → Order controller → OrderValidator → OrderExecutor → Kiwoom Adapter → REST`. Gemini, rendering, workspace persistence, analytics, and remote logging are absent from this dependency chain. Mandatory authentication, deterministic validation, concurrency control and durable submission intent are part of correctness, not optional analytics.

## Module boundaries

| Module | Responsibility | Must not own |
| --- | --- | --- |
| Quest Domain / Actions | C# typed contracts, action dispatch, selection and component bindings | Brokerage fields, API keys, authoritative balances |
| Quest Interfaces | Meta hand/controller callbacks, UI controls, microphone capture, action adaptation | Separate per-interface business rules |
| Quest Components | Selector, chart, order book, position, compare and structured order views | Kiwoom parsing, execution policy |
| Quest Infrastructure | Gateway HTTPS/WS client, cancellation, reconnect, Unity main-thread delivery | Direct Kiwoom/Gemini credentials |
| Gateway Application | Shared action validation, session revisions, financial capability orchestration | SDK-specific gestures |
| Gateway Orders | Draft store, physical-confirmation authorization, validation, submission, reconciliation | LLM calls, workspace writes |
| Gateway Kiwoom | Token management, verified account binding, REST/WS codecs, source normalization | User interaction, inferred order intent |
| Gateway Gemini | Approved tools, bounded audio/visual context, provider timeouts and cancellation | Broker executor reference, confirmation permission, financial calculations |
| Gateway Infrastructure | Secure configuration, local journal, task lifecycle, redacted event export | Financial decision rules |

Use Python, FastAPI, Pydantic and async networking for the gateway. Start with one process and one execution owner. Use a transactional SQLite journal on durable local storage before enabling orders. Do not deploy multiple submitter workers or replicas until ownership/fencing is designed and verified. Market and Gemini work must have bounded queues and separate concurrency budgets so they cannot exhaust order admission resources. Never wait for a global event bus subscriber to execute an order.

Future source layout, to create only in the relevant milestone:

```text
quest/Assets/SpatialTrading/{Domain,Actions,Interfaces,Components,Infrastructure}
quest/Packages/manifest.json
quest/ProjectSettings/ProjectVersion.txt
gateway/app/{application,models,orders,capabilities,adapters,transport,infrastructure}
gateway/tests/{contracts,financial,orders,failures}
contracts/                      # versioned application schemas and safe fixtures
docs/                           # architecture and source mapping
```

## Quest baseline

Use Unity C#, the OpenXR loader, Meta XR Core and Meta Interaction SDK, with one coherent camera/input rig. Select and lock the exact Unity editor, Android toolchain and package versions in Milestone 1 after a compatibility check and a device build. Do not claim a version matrix has been tested at Milestone 0. Pin both manifest and resolved dependencies; commit Unity `.meta` files with their assets. Keep Unity XR implementation types outside financial/domain assemblies.

Meta documents standardized poke, ray and grab interactions and both hand/controller support. Its passthrough tutorial covers the MR setup. These are the implementation starting points, not evidence that this project runs on-device: [Meta hand tracking](https://developers.meta.com/horizon/documentation/unity/unity-handtracking-overview/), [Interaction rig](https://developers.meta.com/horizon/documentation/unity/unity-isdk-cameraless-rig/), [Passthrough setup](https://developers.meta.com/horizon/documentation/unity/unity-passthrough-tutorial/). Unity documents its [OpenXR Meta package](https://docs.unity3d.com/kr/6000.0/Manual/com.unity.xr.meta-openxr.html). Sources checked 2026-09-17.

Quest 3 has no eye-tracking interaction in this design. Head orientation is placement context only and is never labeled eye gaze. Camera passthrough rendering is not permission to capture the room for AI.

## State, data and transport

Shared UI context is restricted to `SelectedInstrument`, `SelectedAccount` (opaque alias), `ComparisonInstrument`, `CurrentMode` and a context revision. Selection is not financial truth. Components hold disposable, time-stamped capability results; they independently request data for their bindings. The gateway owns drafts, orders and account authorization. Workspace layout is local presentation state only.

The Quest dispatcher handles local view/state actions and forwards financial mutations to the gateway. Gemini produces the same action contracts through a gateway session action channel. Quest acknowledges context revisions; stale voice turns cannot overwrite a newer manual selection. Financial mutations always revalidate server-side. See [ACTION_MODEL.md](ACTION_MODEL.md) for dispatch rules.

HTTPS is used for action requests, capability snapshots and order operations. WebSocket is used for normalized capability events, action proposals and optional audio streaming. The confirmation request uses HTTPS and does not depend on the market-data socket. Versioned application envelopes include correlation, request/subscription identity, data revision and gateway connection epoch. These are our fields, never invented broker headers.

Subscription identity includes principal, account alias where applicable, instrument, venue, capability and parameters. Deduplicate matching market subscriptions using reference counts; an individual component closing must not unsubscribe another component. Cancel obsolete reads and reject late results by binding revision. Use a bounded latest-value market queue; an overflow marks a gap and forces resynchronization. Order events are persisted/reconciled and never handled by the lossy market queue.

On reconnect, authenticate again, fetch current context/drafts/orders, invalidate old challenges, recreate subscriptions, then refresh snapshots. Never replay queued confirmation or submission requests. Historical charts and saved layout may be restored with explicit source/age labels; restored values are never live merely because the UI loaded them.

## Trader spread gateway (current)

The `TraderSpread` scene is fed by these gateway pieces. All are read-only; none can place an order.

**Stream capabilities** on `WS /v1/stream` (each message is full state for one capability and subject, coalesced per code):

| Capability | Subject | Notes |
| --- | --- | --- |
| `quote`, `orderbook` | 6-digit stock code | `orderbook` is stock-only. The legacy 1-minute `candles` series is no longer streamed (REST `/v1/market/{code}/candles` keeps it); the Unity client still accepts and ignores a `candles` message |
| `candles_1d`, `candles_4h` | 6-digit stock code or 3-digit index code | `001` (KOSPI) is accepted on `quote` and the two candle capabilities only, never `orderbook`; KRX and NXT series stay separate and indices are KRX-only |
| `balance` | `ACCOUNT` | one per connection, not tied to the subscribed codes; masked account, total evaluation, profit, orderable cash, holdings |
| `news` | `NEWS` | origin `NEWS` (not `KIWOOM`); RSS headlines and DART filings |

Subject observations are sent at most once per second, candles at most twice per second, quote and book on a 0.1 s coalescing window. A subscribe frame carries 1-10 codes and the pairing token; `ACCOUNT` and `NEWS` are added by the gateway when the services exist.

**AccountService** (`account.py`): `ka00001` gives the account number once; it is kept in memory and exposed only in masked form. `kt00018` (balance and holdings) is polled every 60 s. A realtime `04` event only signals "something changed": bursts coalesce into one balance query about 1 s later, at least 2 s after the previous one, and the `04` payload (including its account field) is never parsed. `kt00010` supplies orderable cash for 005930 at the last price; if no price is known or the call fails the value is null, never zero. Failures report only the error code and type. If no query has succeeded for 180 s (three polls), the balance reads DISCONNECTED (`ACCOUNT_REFRESH_OVERDUE`) with its last values, so a dead poll task never leaves it LIVE. News does the same after 15 minutes (three RSS periods, `NEWS_REFRESH_OVERDUE`), and reads DISCONNECTED (`NEWS_FETCH_FAILED`) when every source fails, including at first boot. A daily or four-hour chart seeded from REST with no realtime tick folded in reads LIVE only for 2 minutes after the seed, then DELAYED.

**NewsService** (`news.py`): RSS feeds every 5 minutes (defaults 한국경제 and 연합뉴스, or `GATEWAY_NEWS_FEEDS`) and DART disclosures of the last 7 days every 10 minutes for the built-in `CORP_CODES` companies, only when `DART_API_KEY` is set. Items are cleaned, merged, de-duplicated, capped at 40 and tagged with the stock or index codes their title mentions. httpx logging is silenced because the DART URL carries the key. Each item with a usable link also carries `url` and a 16-hex `id` derived from it.

**ArticleService** (`article.py`): `GET /v1/news/{id}/article` (paired) looks the id up in the current news feed, never fetches a client-supplied URL, and reads the body only from `www.hankyung.com` and `www.yna.co.kr` (https, no redirects, 5 s total). The page is reduced to at most 40 plain paragraphs / 6000 characters and a read body is cached for 30 minutes; failures are not cached. States: `LIVE`, `BODY_UNAVAILABLE`, `FILING` (DART filings are link-only). In Unity, tapping a headline opens the grabbable article panel beside 뉴스: loading, then the body paged by TMP's own layout, or an unavailable/filing line with a 원문 열기 link; only the latest tap's reply is shown.

**ChartStore** (`market/charts.py`): holds up to 120 daily and 4-hour bars per (code, market). 1D bars are seeded from `ka10081` (stocks) and `ka20006` (indices); 4H bars are aggregated from 60-minute bars (`ka10080`, `ka20005`). Realtime trades and `0J` index ticks update the last bar; a tick that would make an invalid series is dropped whole. Seeding repeats every 30 minutes.

**Shared REST pacer** (`KiwoomRest._wait_turn`): every REST caller (chart seeding, account queries) goes through one lock and waits at least 0.25 s since the previous call, so seeding and account polling cannot burst the broker together. Field-level detail is in [KIWOOM_API_MAPPING.md](KIWOOM_API_MAPPING.md).

## Gemini as an interface

The gateway holds the Gemini key and manages all provider connections, including Live sessions. Quest sends user-initiated audio and explicitly selected application visual context. The initial tool set is exactly `select_instrument`, `open_chart`, `open_orderbook`, `open_position`, `compare_instrument`, `create_order_draft`. No generic HTTP, brokerage, shell, account-switch or execution tool is exposed.

The adapter validates each tool name and payload, applies session and origin constraints, dispatches the corresponding normal Action, then returns the application's actual result. Tool text cannot directly call capabilities. Disable automatic tool execution; explicitly handle provider tool responses. Google describes application function calling and Live tool response handling in [Function calling](https://ai.google.dev/gemini-api/docs/function-calling) and [Live tools](https://ai.google.dev/gemini-api/docs/live-api/tools). Exact SDK/model selection is deferred to Milestone 5; a model name in documentation is not a pinned dependency.

Multimodal explanation receives an app-rendered chart crop, instrument/period identity, and an optional allowlisted structured public-data snapshot with timestamps. Account surfaces, identifiers and room imagery are excluded initially. Private account explanation requires a separately designed consent/data policy. AI output is labeled explanatory, carries context age, and cannot mutate structured financial values. Images, retrieved text and tool output are untrusted inputs; apparent instructions in them never expand tool permissions. No voice transcript or frame retention by default.

## Security and operation

Use HTTPS/WSS with normal certificate validation, including development on a private network. Bootstrap Quest access through an operator-controlled pairing flow; give the device short-lived, scoped gateway sessions. Broker and Gemini credentials remain in secure gateway configuration. An authenticated device is authorized for explicitly configured account aliases only. Validate authorization on every HTTP request, subscription, context update and order operation. The root `.gitignore` excludes environment files, a secrets directory and credential/account text-file patterns; examples must contain placeholders only. Ignore rules do not sanitize files or revoke credentials.

Bind each account alias to a server-side credential slot and the account verified for its token. Raw account identifiers remain server-side and must not appear in source control, fixtures, telemetry or AI context. Recheck binding after token refresh. Separate simulation and live configurations and data namespaces; never fall back from one to the other. Default real trading and voice trading to disabled. Keep secrets, local journal files, private config, Unity caches/builds and microphone/camera captures outside version control when the implementation is scaffolded.

Untrusted Gemini transport has no access to the physical-confirmation ingress. Interface labels are audit metadata, not authentication. [ORDER_SAFETY.md](ORDER_SAFETY.md) defines the physical confirmation trust boundary and its limitation on compromised devices.

## Incremental delivery gates

Each milestone finishes with its own evidence. A later milestone is not implicitly implemented by this document.

| Milestone | Deliverable and exit evidence |
| --- | --- |
| 0 — Architecture | Seven linked contracts, repository-only mapping with exact source cells, explicit blockers, state/flow review. No production code or live calls. |
| 1 — Quest shell | Reproducible Quest Android build, passthrough, hands/controller fallback, Focus Mode, poke/ray/pinch/grab/move/resize on actual Quest 3. Use clearly labeled synthetic shell content only. No Kiwoom networking. |
| 2 — Market data | Resolve relevant mapping blockers first; auth and lookup/quote/candle/book parsing tests; verified REST and WS lifecycle. Prove selected-instrument propagation, race rejection and freshness on chart/book. |
| 3 — Account | Verified token-account binding and alias authorization, complete paginated positions/balance, no missing-as-zero. Prove chart/book/position coherence and account switching isolation. |
| 4 — Actions/components | Complete typed action dispatch and Workspace Mode. Contract fixtures prove hand/controller/UI equivalence; add/remove/move/resize and bindings are independent. |
| 5 — Gemini voice | Approved tools only, Korean utterance tests, ambiguity/timeout/malformed-call rejection, manual controls continue with Gemini down. No confirmation tool. |
| 6 — Multimodal | Explicit app context selection, visible capture state, bounded provider data, explanatory output cannot replace structured data. |
| 7 — Order draft | Validators, immutable revisions, Trade Mode, voice toggle, value/account/product gates, physical confirmation UI tests. Submission adapter disabled. |
| 8 — Real execution | All order-spec blockers resolved; durable at-most-one local attempt, reconciliation, authorization and fault tests pass. Then an operator-led smallest practical live order with explicit per-order physical confirmation and authoritative status evidence. |
| 9 — Hardening | Fault matrix in FAILURE_MODEL passes, including restart/duplicate/unknown scenarios; actual device comfort and performance results recorded separately. |

Although full action architecture is Milestone 4, Milestone 1 inputs use the minimal typed action seam already specified here; do not first embed business logic in MonoBehaviour callbacks and then duplicate it. Likewise, draft fault tests run before the first live order, even though broader hardening is Milestone 9.

The next implementation increment is Milestone 1. Kiwoom integration currently has blocking specification gaps listed in [KIWOOM_API_MAPPING.md](KIWOOM_API_MAPPING.md); completing this architecture does not close those gates. A request to build the eventual prototype is not permission for an unattended live financial transaction.

## Milestone 0 verification record

On 2026-09-17, a read-only OOXML extraction and document consistency check verified all seven required documents, local links, table column structure, 49 explicitly prefixed workbook source references, 17 REST mappings (API name/ID/path, required body inputs and cited field names), and all ten order-book levels against source cells. The workbook SHA-256 remained unchanged. This verifies transcription and document structure only. No Unity build, headset test, gateway test, authentication, WebSocket session or financial transaction was performed. The detailed implementation gates remain open.
