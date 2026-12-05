# News Article Panel Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Tapping a headline in the 뉴스 panel opens a grabbable 기사 panel beside it with the article body fetched by the gateway, plus a "원문 열기" fallback to the Quest browser.

**Architecture:**
- **Gateway:** keeps each news item's link and gives it a 16-hex `id`. A new paired route returns the extracted body for an `id` the gateway already holds. It never fetches a client-supplied URL.
- **Unity:** decodes the new fields and adds `PanelId.Article`, which starts dismissed and never appears in the dock. The workspace floats the Article panel beside News when a headline is tapped and fetches the body over HTTPS with the pairing token.

**Tech Stack:**
- Gateway: Python 3.11, FastAPI, httpx, pydantic v2, stdlib `html.parser`. No new dependencies.
- App: Unity 6000.0.67f1 (pinned), Meta Interaction SDK, TextMeshPro, UnityWebRequest.

**Spec:** `docs/superpowers/specs/2026-12-06-news-article-panel-design.md`

## Global Constraints

- **Secrets:**
  - Never print or commit keys, tokens or account numbers.
  - Never read `gateway/.env` into output.
  - Never open `docs/*_appkey.txt` or `docs/*_secretkey.txt`.
  - Logs carry exception type names only, never URLs.
- **Orders:** `/v1/orders` stays 404.
- **Pairing:** the new route uses `dependencies=paired`, which brings the existing PairingGuard lockout with it.
- **Allowed article hosts:**
  - Body fetch: `www.hankyung.com` and `www.yna.co.kr` only.
  - Filing links: `dart.fss.or.kr`, link only, no fetch.
  - "원문 열기" requires `https` and one of those three hosts, checked again on the client.
- **Body limits:**
  - At most 40 paragraphs and 6,000 characters in total.
  - Cache 30 minutes per id.
  - Fetch timeout 5 seconds.
  - Any failure yields `BODY_UNAVAILABLE`.
- **Exact copy:**
  - Loading: `본문 불러오는 중`
  - Failure: `본문을 불러오지 못했습니다 · 원문 열기로 보세요`
  - Button: `원문 열기`
  - Filing line: `공시 · {filing_type}`
- **Code layout:**
  - Files compiled by `tests/Domain/Domain.Tests.csproj` (`Domain/*.cs`, GatewayContract.cs, GatewayStreamContract.cs, PanelViews.cs, …) must not use UnityEngine.
- **Commands:**
  - Gateway tests: `uv run --project gateway pytest gateway/tests -q`
  - Domain tests: `DOTNET=~/.dotnet/dotnet scripts/test_domain.sh`
  - Unity: `UNITY_EDITOR=/Users/yujin-an/Applications/UnityEditors/6000.0.67f1/Unity.app/Contents/MacOS/Unity scripts/unity.sh test|scene|validate|build`
- **Commits:**
  - Stage files explicitly by path and never stage `.claude/`.
  - Every commit message ends with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- **Live gateway:** it runs from this working tree under launchd (`com.kiwoomxr.gateway`). Do **not** restart it during Tasks 1–5. See Task 6.

## Review Focus

1. **Old headset, new gateway.** An old APK decodes news with exactly 6 keys. The decoder must accept both 6 and 8 keys, and the gateway restarts only after the new APK is installed. Owned by Task 3 (both shapes decode) and Task 6 (restart order).
2. **Headline with no id.** An item without a link, or a filing without `rcept_no`, must render as a row that does nothing on tap and does not throw. Owned by Task 3 (null id/url decode) and Task 5 (`TryRowAt` returns false for a row without an id).
3. **Stale response.** When the user taps A, then B, and A's body arrives last, the panel shows B. Owned by Task 3: `LatestRequest` accepts only the newest ticket.
4. **Unknown or forged id.** A request for an id that is not in the current list returns 404 and makes no outbound request. Owned by Task 2.
5. **Long or empty bodies.** A paragraph longer than a page splits across pages without losing text. A LIVE article with zero paragraphs is treated as `BODY_UNAVAILABLE`. Owned by Task 2 (empty extraction becomes BODY_UNAVAILABLE) and Task 3 (paging).

---

### Task 1: Gateway — news items carry `id` and `url`

**Files:**
- Modify: `gateway/src/spatial_gateway/models.py` (NewsItem, about line 204)
- Modify: `gateway/src/spatial_gateway/news.py`:
  - `parse_rss` (:64)
  - `parse_dart` (:80)
  - `NewsService` (:109)
- Test: `gateway/tests/test_news.py`

**Interfaces:**
- Produces:
  - `NewsItem.id: str | None = None`, pattern `^[0-9a-f]{16}$`.
  - `NewsItem.url: str | None = None`, max length 500, must start with `https://`.
  - `news.item_id(url: str) -> str`: the first 16 hex characters of `sha1(url.encode()).hexdigest()`.
  - `NewsService.find(item_id: str) -> NewsItem | None`: scans `merge_items(self.items.values())`.

- [ ] **Step 1: Write failing tests** in `test_news.py`:

```python
def test_rss_items_keep_link_and_id():
    items = parse_rss(FIXTURES.joinpath("rss_hankyung.xml").read_bytes(), "한국경제")
    first = items[0]
    assert first.url == "https://www.hankyung.com/article/202610279079i"   # fixture line 12
    assert first.id == item_id(first.url) and len(first.id) == 16

def test_rss_item_without_https_link_has_no_id():
    items = parse_rss(rss_xml(["제목"]), "한국경제")   # helper emits no <link>
    assert items[0].id is None and items[0].url is None

def test_dart_items_link_to_the_filing_viewer():
    rows = json.loads(FIXTURES.joinpath("dart_list_005930.json").read_text())
    item = parse_dart(rows, "005930")[0]
    assert item.url == "https://dart.fss.or.kr/dsaf001/main.do?rcpNo=20261026000017"
    assert item.id == item_id(item.url)

async def test_find_returns_the_current_item_by_id(): ...
    # poll a service built with service(net); find(items[0].id) is items[0]; find("0"*16) is None
```

- [ ] **Step 2: Run and confirm they fail.** Run `uv run --project gateway pytest gateway/tests/test_news.py -q`. Expected: FAIL on missing `url`/`item_id`.
- [ ] **Step 3: Implement.**
  - Read `<link>` (CDATA or plain text, stripped) in `parse_rss`. Keep the link only when it starts with `https://` and its host is in `FEED_LABELS`. Otherwise `id`/`url` are None.
  - In `parse_dart`, read `rcept_no`. Keep it only when it matches `^\d{14}$`.
  - Leave the dedupe in `merge_items` unchanged.
- [ ] **Step 4: Run the full gateway suite.** Expected: all pass. The existing NewsItem constructions still work because the new fields default to None.
- [ ] **Step 5: Commit.** Message: "Keep each news item's link and give it a stable id".

### Task 2: Gateway — article extraction, cache and route

**Files:**
- Create: `gateway/src/spatial_gateway/article.py`
- Modify:
  - `gateway/src/spatial_gateway/models.py`: add the `Article` model.
  - `gateway/src/spatial_gateway/app.py`: in lifespan, add `hub.article = ArticleService(client, hub.news, _now)` next to `hub.news` (:137). Add the route after the market routes.
- Create fixtures:
  - `gateway/tests/fixtures/article_hankyung.html` and `article_yna.html`: real pages saved once with plain `curl`. Trim to under 60 KB, keeping the body container.
- Test: `gateway/tests/test_article.py`

**Interfaces:**
- Consumes: `NewsService.find`, `NewsItem.id/url` (Task 1).
- Produces:
  - `models.Article(Contract)` with fields:
    - `id: str`
    - `kind: Literal["NEWS","FILING"]`
    - `source: str`
    - `title: str`
    - `published_at: datetime`
    - `url: str`
    - `filing_type: str | None`
    - `paragraphs: tuple[str, ...]` (max_length 40)
    - `state: Literal["LIVE","BODY_UNAVAILABLE","FILING"]`
  - `article.extract_paragraphs(html: bytes, host: str) -> list[str]`, built on `html.parser.HTMLParser`.
    - Collect the text of `<p>` elements, and of direct text blocks separated by `<br>`, inside the site's body container.
    - Drop empty lines, lines containing `@` (reporter e-mail) and photo captions, the lines inside `figure`/`figcaption`.
    - Collapse whitespace and dedupe.
    - Cap at 40 paragraphs and 6,000 characters in total, truncating the last paragraph.
    - Containers:
      - hankyung: `id="articletxt"`.
      - yna: `class` containing `story-news`.
      - Verify both against the saved fixtures and adjust if the live markup differs.
  - `article.ArticleService(client, news: NewsService, clock)`, with `async get(item_id) -> Article | None`:
    - Unknown id: None, and no HTTP call.
    - FILING: `state="FILING"`, empty paragraphs, no fetch.
    - Host not allowed: `BODY_UNAVAILABLE`, no fetch.
    - Fetch with `client.get(url, headers={"User-Agent": USER_AGENT}, timeout=5)`.
    - Non-200, an exception, or empty extraction: `BODY_UNAVAILABLE`.
    - Cache `(fetched_at, Article)` per id for 30 minutes from `clock()`.
  - Route: `GET /v1/news/{item_id}/article`.
    - `item_id: Annotated[str, Path(pattern=r"^[0-9a-f]{16}$")]`, `response_model=Article`, `dependencies=paired`.
    - Returns 404 with `{"error": "NOT_FOUND"}` when `hub.article` is None or `get` returns None.

- [ ] **Step 1: Write failing tests:**
  - `test_extracts_hankyung_body`: at least 3 paragraphs, none containing `@`, total length 6,000 or less.
  - `test_extracts_yna_body`: same assertions.
  - `test_caps_paragraphs_and_characters`: synthetic HTML with 100 `<p>` of 200 characters gives 40 paragraphs or fewer and 6,000 characters or fewer.
  - `test_unknown_id_makes_no_request`: the MockTransport handler counts calls. `get("0"*16)` is None and the count is 0.
  - `test_filing_returns_link_without_fetch`: state FILING, paragraphs empty, count 0.
  - `test_failed_or_empty_fetch_is_body_unavailable`: covers 500, a raised `httpx.ConnectError`, and HTML with no container.
  - `test_cache_serves_second_get_without_fetch`: the second fetch is made only once the clock has advanced past 30 minutes.
  - Route tests in `test_stream.py` style with a fake `hub.article`:
    - No token: 401.
    - Bad id pattern: 422.
    - Unknown id: 404 `{"error":"NOT_FOUND"}`.
    - Known id: 200 with exactly the Article keys.
    - `/v1/orders` still 404.
- [ ] **Step 2: Run and confirm they fail.** Run `uv run --project gateway pytest gateway/tests/test_article.py -q`.
- [ ] **Step 3: Implement** `article.py`, the model and the route.
- [ ] **Step 4: Run the full gateway suite.** Expected: all pass.
- [ ] **Step 5: Commit.** Message: "Serve an extracted article body for a known news id".

### Task 3: Unity contracts and views (pure C#, domain-tested)

**Files:**
- Modify `Domain/AccountAndNews.cs`:
  - `NewsItem` gains `string Id`, `string Url`.
  - New ctor overload with two trailing optional parameters, default null.
- Add `Domain/ArticleDocument.cs`:
  - `public enum ArticleState { Live, BodyUnavailable, Filing }`.
  - `ArticleDocument` with `Id, IsFiling, Source, Title, PublishedAt, Url, FilingType, IReadOnlyList<string> Paragraphs, State`.
  - `LatestRequest`: `int Next()`, `bool IsCurrent(int ticket)`.
- Modify `Runtime/Market/GatewayContract.cs`:
  - `News` accepts 6 keys, or 8 with `id`+`url`, following the `reference` precedent at :39.
  - New `public static ArticleDocument Article(string json)`.
- Modify `Runtime/Market/GatewayStreamContract.cs`:
  - `public static Uri ArticleUri(Uri stream, string id)`.
  - `public static bool AllowedArticleUrl(string url)`.
- Modify `Runtime/Components/PanelViews.cs`:
  - `NewsRowView` gains `Id`, `Url`, `FilingType`, filled by `NewsView.Rank`.
  - New `ArticleView` with exact copy constants and `Pages(...)`.
- Tests, all under `Tests/EditMode/`:
  - `GatewayStreamContractTests.cs` (news shapes).
  - `GatewayContractTests.cs` (Article).
  - New `ArticleViewTests.cs`.
  - `PanelViewsTests.cs:71` (new ctor).

**Interfaces:**
- `GatewayStreamContract.ArticleUri(new Uri("wss://h.ts.net/kxr/v1/stream"), id)` returns `https://h.ts.net/kxr/v1/news/{id}/article`.
  - `ws://10.0.0.2:8471/v1/stream` maps to `http://10.0.0.2:8471/v1/news/{id}/article`.
  - Throws `ArgumentException` when the path does not end with `/v1/stream` or when the id does not match `^[0-9a-f]{16}$`.
- `AllowedArticleUrl` is true only for `https` and a host in `{www.hankyung.com, www.yna.co.kr, dart.fss.or.kr}`. There must be no user info.
- `GatewayContract.Article` uses strict keys, exactly the nine Article fields.
  - Throws `GatewayContractException` (the existing invalid path) on any mismatch.
  - LIVE with zero paragraphs decodes as `BodyUnavailable`.
- `ArticleView`:
  - `const string Loading = "본문 불러오는 중"`.
  - `const string Unavailable = "본문을 불러오지 못했습니다 · 원문 열기로 보세요"`.
  - `const string OpenOriginal = "원문 열기"`.
  - `static string FilingLine(string type) => "공시 · " + type`.
  - `static IReadOnlyList<IReadOnlyList<string>> Pages(IReadOnlyList<string> paragraphs, int charsPerPage)`.
    - Packs whole paragraphs. A paragraph longer than `charsPerPage` splits at the last space at or before the limit, or hard-splits when there is no space.
    - Joining all pages reproduces the text, with whitespace at the split points as the only difference.

- [ ] **Step 1: Write failing tests:**
  - News decode with 6 keys gives null Id/Url.
  - News decode with 8 keys gives the values.
  - With 7 keys, or 8 keys where `id` is malformed, decoding throws.
  - `ArticleUri` maps wss and ws, and throws on a bad path or id.
  - `AllowedArticleUrl` cases: allowed https host true; http false; `evil.com` false; `https://u@www.yna.co.kr/x` false.
  - `Article` decode round-trips a sample JSON. LIVE with empty paragraphs decodes as BodyUnavailable. An extra key throws.
  - `Pages`:
    - `Pages(["a b c d e f"], 5)` gives 2 or more pages, and the joined text equals the original with spaces normalized.
    - `Pages([], 100)` is empty.
  - `LatestRequest`: `t1=Next(); t2=Next(); IsCurrent(t1)==false; IsCurrent(t2)==true`.
- [ ] **Step 2: Confirm failure** with `DOTNET=~/.dotnet/dotnet scripts/test_domain.sh`.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run the domain tests.** Expected: all pass, previous count plus the new tests.
- [ ] **Step 5: Commit.** Message: "Decode news ids and article bodies, derive the article address, page article text".

### Task 4: Unity layout — `PanelId.Article`, dismissed by default, never docked

**Files:**
- Modify `Domain/SpreadLayout.cs`:
  - Enum: add `Article` last.
  - `DefaultRect(Article) = new PanelRect(Plane.Eye, 13, -7, 6, 11)`, the cells right of News.
  - `Limits(Article)`: minW 5, minH 6, maxW 10, maxH 12.
  - `Reset()` leaves Article dismissed.
  - New `public static bool Docked(PanelId id) => id != PanelId.Article`.
- Modify `Runtime/Spread/SpreadDock.cs`:
  - :51 builds a button only for `Docked` ids.
  - :118 is unchanged otherwise.
- Modify `Runtime/Spread/PalmTray.cs`:
  - :80-90 `Abbreviation` gets an explicit case, `"기사"`.
  - :224-227 icons: only `Docked` ids.
- Test: `Tests/EditMode/SpreadLayoutTests.cs`:
  - Update the `All` array and the `Spec` defaults.
  - `AssertNoOverlap` covers only non-dismissed ids.
  - `Dismissed` after reset equals `{Article}`.

**Interfaces:**
- Produces: `SpreadLayout.Docked(PanelId)`.
- `layout.Dismissed` after `TraderDefault()` contains exactly `PanelId.Article`.
- `layout.Restore(Article)` is never called by the dock.

- [ ] **Step 1: Write failing tests:**
  - `Reset_leaves_article_dismissed`.
  - `Docked_excludes_article_only`.
  - `Article_limits` (5, 6, 10, 12).
  - The existing all-ids tests are updated to the new enum.
- [ ] **Step 2: Confirm failure** with the domain test script.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run the domain tests.** Expected: pass.
- [ ] **Step 5: Commit.** Message: "Add the article panel id, dismissed by default and kept out of the dock".

### Task 5: Unity runtime — tappable headlines, Article panel, fetch, workspace flow

**Files:**
- Modify `Runtime/Components/NewsPanel.cs`. Rows become `Holo.Button` (pattern: WatchlistPanel.cs:140-153). Add:
  - `event Action<NewsRowView> ArticleRequested`.
  - `void SetSelected(string id)`: the highlighted row uses the existing selected-row tint style from WatchlistPanel.
  - `bool TryRowAt(Vector3 world, out NewsRowView row)`.
  - Rows whose `Id` is null are not interactable, and `TryRowAt` returns false for them.
- Create `Runtime/Components/ArticlePanel.cs : HoloPanel`. Layout from top:
  - Header: source chip, time, close reserve.
  - Title: 22 mm text, at most 3 lines.
  - Body: paragraphs of the current page at `HoloStyle` body size, line-wrapped.
  - Footer row of buttons, each target at least 55 mm: `◀` `p/n` `▶` and `원문 열기`.
  - Events: `OpenOriginalRequested`.
  - Methods:
    - `void ShowLoading(NewsRowView row, PanelRect rect)`.
    - `void Show(ArticleDocument doc, PanelRect rect)`.
    - `void ShowUnavailable(NewsRowView row, PanelRect rect)`.
  - Paging:
    - `charsPerPage` comes from the body box: `floor(bodyH / lineH) * floor(bodyW / (fontSize*0.55))`. Recompute on resize.
    - Page buttons hide when there is one page.
    - Filing: show `ArticleView.FilingLine(type)` instead of the body.
- Create `Runtime/Market/ArticleClient.cs` with `IEnumerator Fetch(Uri uri, string token, Action<ArticleDocument> done, Action failed)`.
  - UnityWebRequest GET with the `X-Pairing-Token` header and a 6 s timeout.
  - 200: decode via `GatewayContract.Article`. Any other result, including a decode exception, calls `failed`.
  - Never log the URL or the token.
- Modify `Runtime/Market/MarketDataSession.cs`: add `public static bool TryGatewaySettings(out Uri url, out string token)`, which wraps the private `LoadSettings`.
- Modify `Runtime/Spread/SpreadWorkspace.cs`:
  - **Awake:** wire `news.ArticleRequested += OpenArticle`. Wire `article.OpenOriginalRequested`: when `AllowedArticleUrl(url)` passes, call `Application.OpenURL`.
  - **`public void OpenArticle(NewsRowView row)`:**
    - If Article is dismissed, place it beside News, then `Appear`.
    - Then `ShowLoading`, `SetSelected(row.Id)`, take a `LatestRequest` ticket and start `ArticleClient.Fetch`.
    - Results for a stale ticket are dropped.
    - If there are no gateway settings, go straight to `ShowUnavailable`.
  - **Placement beside News:**
    - Take the pose of News from `PoseFor`, offset along `rot*Vector3.right` by `(halfW(News)+halfW(Article))` in metres, using `HoloStyle.SizeFor` and the plane scale.
    - Then `_layout.Float(Article, plane)` and write `_free[Article] = (local, newsYaw, newsPitch, spun:false)` directly. Do not use `Drop`, which re-yaws.
  - **Reset:** Article stays dismissed and inactive (`SetActive(false)`, no fly-away) and the selection clears.
  - **Dismiss(Article)**, by X or throw: clear the News selection.
  - **Render:** the `RenderPanel` switch gets an Article case that re-lays out the current state on resize. Memoize on `(state, page, rect)`.
  - **Editor mouse path** (:656): a click on the News body calls `TryRowAt` and then `OpenArticle`.

**Interfaces:**
- Consumes: Task 3 `ArticleDocument`, `ArticleView`, `LatestRequest`, `ArticleUri`, `AllowedArticleUrl`, and `NewsRowView.Id/Url/FilingType`. Task 4 `PanelId.Article`.
- Produces: `SpreadWorkspace.OpenArticle(NewsRowView)` and `ArticlePanel` for Task 6.

- [ ] **Step 1: Write failing EditMode tests** in `Tests/EditMode/ArticleFlowTests.cs`. Unity test runner, not dotnet; mark them `[Category("Unity")]` if the csproj would otherwise compile them. Otherwise put them in a file the csproj excludes. Check the csproj glob and add an `<Compile Remove=...>` if needed.
  - `NewsPanel_row_without_id_is_not_interactable`.
  - `ArticlePanel_show_pages_long_body` (2 pages or more, footer `p/n` text "1/2").
  - `Workspace_open_article_floats_it_right_of_news`: the Article centre lies to the right of the News centre along the News right vector, at about the distance `halfW(News)+halfW(Article)` (±1 mm), on the same plane and with the same yaw.
  - `Workspace_reset_hides_article`.
- [ ] **Step 2: Confirm failure** with `scripts/unity.sh test`.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run `scripts/unity.sh test` and the domain tests.** Expected: all pass.
- [ ] **Step 5: Commit.** Message: "Open a grabbable article panel from a tapped headline".

### Task 6: Scene, validation, build, docs, rollout

**Files:**
- Modify `Editor/QuestShellProject.cs`:
  - Content switch (:264-272): `ArticlePanel`.
  - `ValidateDefaultPlacement` ternary (:897): `ArticlePanel` for Article.
  - Panel count: `Enum.GetValues(PanelId).Length` instead of the literal `6` (:607).
  - Dock entries: `Docked` count + 1 (:667).
  - Dock overlap and `SpinSquareHitsOthers`: skip dismissed default panels (:375, :684-695).
  - `RenderSample` (:801): render Article with a two-page sample document.
  - Log text (:232).
  - The Article GameObject is saved inactive.
  - `CheckTargets` must pass for the Article footer buttons, each at least 55 mm.
- Modify `docs/INTERACTION_MODEL.md`: add a "Tap headline" row (opens the 기사 panel beside News; 원문 열기 leaves the app for the browser).
- Regenerate `Scenes/TraderSpread.unity`. Move the scene and its `.meta` to scratch first, then `scripts/unity.sh scene`.

- [ ] **Step 1: Run `scripts/unity.sh validate` and confirm it fails** on the new panel before the editor changes.
- [ ] **Step 2: Make the editor changes, then regenerate the scene.**
- [ ] **Step 3: Run `scripts/unity.sh test`, `validate` and `build`.** Expected: exit 0 for each. A post-build "Timeout … async operations" after "Build Finished, Result: Success" is a known benign hang. Confirm with the editor.log line.
- [ ] **Step 4: Commit** the editor changes, the scene and the docs. Message: "Build and validate the article panel; regenerate the scene".
- [ ] **Step 5: Roll out, in this order.**
  1. Install the APK on the headset: `adb install -r quest/Builds/Android/SpatialTrading-Shell.apk`.
  2. Then restart the gateway: `launchctl kickstart -k gui/$(id -u)/com.kiwoomxr.gateway`.
  3. Curl the public `/kxr/health` and check it answers.
  4. Check on the headset: tap a 연합뉴스 headline and see the body; tap a 한국경제 headline; tap a filing and see the filing line; tap 원문 열기 and the browser opens.
