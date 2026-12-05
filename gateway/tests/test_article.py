import asyncio
import time
from datetime import datetime, timedelta
from pathlib import Path
from types import SimpleNamespace

import httpx
from fastapi.testclient import TestClient

from spatial_gateway import article as article_module
from spatial_gateway.app import create_app
from spatial_gateway.article import ArticleService, extract_paragraphs
from spatial_gateway.kiwoom.values import KST
from spatial_gateway.market.hub import MarketHub
from spatial_gateway.models import Article, NewsItem
from spatial_gateway.news import NewsService, item_id
from spatial_gateway.settings import Settings

FIXTURES = Path(__file__).parent / "fixtures"
NOW = datetime(2026, 12, 6, 10, 0, tzinfo=KST)
HK, YNA = "https://www.hankyung.com/article/2026120514307", "https://www.yna.co.kr/view/AKR20261205049800030"
DART = "https://dart.fss.or.kr/dsaf001/main.do?rcpNo=20261201000123"
TOKEN = "p" * 40


def news_item(url, kind="NEWS"):
    return NewsItem(kind=kind, source="한국경제" if kind == "NEWS" else "DART", title="제목", published_at=NOW,
                    mentions=(), id=item_id(url), url=url, filing_type="주요사항보고서" if kind == "FILING" else None)


def service(urls, handler, clock):
    news = NewsService(None, SimpleNamespace(news_feeds=(), dart_api_key=""), lambda: NOW, lambda: None)
    news.items = {"x": [news_item(u, "FILING" if "dart" in u else "NEWS") for u in urls]}
    calls = []

    def counting(request):
        calls.append(str(request.url))
        return handler(request)

    return ArticleService(httpx.AsyncClient(transport=httpx.MockTransport(counting)), news, clock), calls


def page(name):
    return httpx.Response(200, content=(FIXTURES / name).read_bytes())


def test_extracts_hankyung_body():
    paragraphs = extract_paragraphs((FIXTURES / "article_hankyung.html").read_bytes(), "www.hankyung.com")
    assert len(paragraphs) >= 3
    assert not any("@" in p for p in paragraphs)
    assert sum(map(len, paragraphs)) <= 6000
    assert not any("사진=" in p for p in paragraphs)


def test_extracts_yna_body():
    paragraphs = extract_paragraphs((FIXTURES / "article_yna.html").read_bytes(), "www.yna.co.kr")
    assert len(paragraphs) >= 3
    assert not any("@" in p for p in paragraphs)
    assert sum(map(len, paragraphs)) <= 6000
    assert not any("촬영" in p for p in paragraphs)


def test_caps_paragraphs_and_characters():
    html = "<div class='story-news'>" + "".join(f"<p>{i} " + "가" * 200 + "</p>" for i in range(100)) + "</div>"
    paragraphs = extract_paragraphs(html.encode(), "www.yna.co.kr")
    assert 0 < len(paragraphs) <= 40
    assert sum(map(len, paragraphs)) <= 6000


def test_unknown_id_makes_no_request():
    svc, calls = service([HK], lambda r: page("article_hankyung.html"), lambda: NOW)
    assert asyncio.run(svc.get("0" * 16)) is None
    assert calls == []


def test_filing_returns_link_without_fetch():
    svc, calls = service([DART], lambda r: page("article_hankyung.html"), lambda: NOW)
    article = asyncio.run(svc.get(item_id(DART)))
    assert article.state == "FILING" and article.paragraphs == () and article.url == DART
    assert calls == []


def test_live_article_from_fixture():
    svc, calls = service([HK], lambda r: page("article_hankyung.html"), lambda: NOW)
    article = asyncio.run(svc.get(item_id(HK)))
    assert article.state == "LIVE" and len(article.paragraphs) >= 3 and len(calls) == 1


def test_failed_or_empty_fetch_is_body_unavailable():
    def boom(request):
        raise httpx.ConnectError("secret-host-detail")

    for handler in (lambda r: httpx.Response(500), boom, lambda r: httpx.Response(200, content=b"<html><p>x</p></html>"),
                    lambda r: httpx.Response(302, headers={"location": "https://evil.example/"})):
        svc, calls = service([HK], handler, lambda: NOW)
        article = asyncio.run(svc.get(item_id(HK)))
        assert article.state == "BODY_UNAVAILABLE" and article.paragraphs == ()
        assert len(calls) == 1
        assert svc.cache == {}  # failures are retried, not cached


def test_slow_fetch_is_cut_off_by_the_total_timeout(monkeypatch, caplog):
    monkeypatch.setattr(article_module, "FETCH_TIMEOUT", 0.05)

    async def slow(request):
        await asyncio.sleep(2)
        return page("article_hankyung.html")

    svc, calls = service([HK], slow, lambda: NOW)
    t0 = time.monotonic()
    article = asyncio.run(svc.get(item_id(HK)))
    elapsed = time.monotonic() - t0
    assert article.state == "BODY_UNAVAILABLE" and article.paragraphs == ()
    assert elapsed < 1
    assert svc.cache == {}
    assert "article fetch failed: TimeoutError" in caplog.text
    assert "hankyung" not in caplog.text


def test_disallowed_host_is_not_fetched():
    for url in ("https://evil.example/a", "https://www.hankyung.com:8443/a", "https://user@www.hankyung.com/a"):
        news = NewsService(None, SimpleNamespace(news_feeds=(), dart_api_key=""), lambda: NOW, lambda: None)
        item = NewsItem.model_construct(**{**news_item(HK).__dict__, "url": url, "id": item_id(url)})
        news.items = {"x": [item]}
        calls = []
        svc = ArticleService(httpx.AsyncClient(transport=httpx.MockTransport(lambda r: calls.append(r))), news,
                             lambda: NOW)
        assert asyncio.run(svc.get(item_id(url))).state == "BODY_UNAVAILABLE"
        assert calls == []


def test_cache_serves_second_get_without_fetch():
    now = [NOW]
    svc, calls = service([HK], lambda r: page("article_hankyung.html"), lambda: now[0])
    first = asyncio.run(svc.get(item_id(HK)))
    now[0] += timedelta(minutes=29)
    assert asyncio.run(svc.get(item_id(HK))) == first and len(calls) == 1
    now[0] += timedelta(minutes=2)
    asyncio.run(svc.get(item_id(HK)))
    assert len(calls) == 2


def make_client(article):
    hub = MarketHub(lambda: NOW, watch_codes=("005930",))
    hub.article = article
    settings = Settings("appkey-AAAA-1111", "secret-BBBB-2222", TOKEN, ("005930",), ("127.0.0.1", "testserver"))
    return TestClient(create_app(settings, hub=hub, start_broker=False))


class FakeArticle:
    KNOWN = item_id(HK)

    async def get(self, item_id_):
        if item_id_ != self.KNOWN:
            return None
        return Article(id=self.KNOWN, kind="NEWS", source="한국경제", title="제목", published_at=NOW, url=HK,
                       paragraphs=("본문",), state="LIVE")


AUTH = {"X-Pairing-Token": TOKEN}


def test_route_requires_pairing_token():
    assert make_client(FakeArticle()).get(f"/v1/news/{FakeArticle.KNOWN}/article").status_code == 401


def test_route_rejects_bad_id():
    assert make_client(FakeArticle()).get("/v1/news/xyz/article", headers=AUTH).status_code == 422


def test_route_unknown_id_is_404():
    for article in (FakeArticle(), None):
        response = make_client(article).get(f"/v1/news/{'0' * 16}/article", headers=AUTH)
        assert response.status_code == 404 and response.json() == {"error": "NOT_FOUND"}


def test_route_known_id_returns_article_keys():
    response = make_client(FakeArticle()).get(f"/v1/news/{FakeArticle.KNOWN}/article", headers=AUTH)
    assert response.status_code == 200
    assert set(response.json()) == {"id", "kind", "source", "title", "published_at", "url", "filing_type",
                                    "paragraphs", "state"}


def test_orders_still_404():
    assert make_client(FakeArticle()).post("/v1/orders", headers=AUTH).status_code == 404
