"""News article body: fetched from the publisher on demand, reduced to plain paragraphs, cached briefly."""

import asyncio
import logging
import re
from datetime import datetime, timedelta
from html.parser import HTMLParser
from urllib.parse import urlsplit

import httpx

from spatial_gateway.models import Article
from spatial_gateway.news import USER_AGENT, NewsService

log = logging.getLogger(__name__)

# Only these hosts are ever fetched, whatever the feed said.
ALLOWED_HOSTS = frozenset({"www.hankyung.com", "www.yna.co.kr"})
CACHE_TTL = timedelta(minutes=30)
CACHE_MAX = 200
MAX_PARAGRAPHS = 40
MAX_CHARS = 6000
MAX_BYTES = 2_000_000
# Whole-request limit in seconds (httpx's own timeout is per phase, so a slow trickle could outlast it).
FETCH_TIMEOUT = 5

_SPACE = re.compile(r"\s+")
_VOID = {"br", "img", "hr", "input", "meta", "link", "area", "base", "col", "embed", "source", "track", "wbr"}
_SKIP = {"figure", "figcaption", "aside", "script", "style", "button", "noscript", "iframe", "template"}
_BLOCK = {"p", "div", "li", "h1", "h2", "h3", "h4", "ul", "ol", "table", "tr", "section", "article"}


def _is_container(host: str, tag: str, attrs: dict) -> bool:
    if host == "www.hankyung.com":
        return attrs.get("id") == "articletxt"
    if host == "www.yna.co.kr":
        return "story-news" in (attrs.get("class") or "").split()
    return False


class _Body(HTMLParser):
    """Collects text lines from the site's body container.

    hankyung keeps the text as bare text separated by <br>; yna wraps each paragraph in <p>, with writer and
    ad blocks (text outside <p>) around it, so yna lines come from <p> only.
    """

    def __init__(self, host: str):
        super().__init__(convert_charrefs=True)
        self.host, self.only_p = host, host == "www.yna.co.kr"
        self.depth = 0       # open elements inside the container; 0 = outside
        self.skip = 0        # open elements inside figure/aside/script/...
        self.in_p = 0
        self.buf: list[str] = []
        self.lines: list[str] = []
        self.done = False

    def _flush(self) -> None:
        text = _SPACE.sub(" ", "".join(self.buf)).strip()
        self.buf = []
        if text:
            self.lines.append(text)

    def handle_starttag(self, tag, attrs):
        if self.done:
            return
        if self.depth == 0:
            if _is_container(self.host, tag, dict(attrs)) and tag not in _VOID:
                self.depth = 1
            return
        if tag == "br":
            if not self.skip:
                self._flush()
            return
        if tag in _VOID:
            return
        self.depth += 1
        if tag in _SKIP:
            self.skip += 1
        elif self.skip == 0:
            if tag in _BLOCK:
                self._flush()
            if tag == "p":
                self.in_p += 1

    def handle_endtag(self, tag):
        if self.depth == 0 or tag in _VOID:
            return
        if tag in _SKIP:
            self.skip = max(0, self.skip - 1)
        elif self.skip == 0:
            if tag in _BLOCK:
                self._flush()
            if tag == "p":
                self.in_p = max(0, self.in_p - 1)
        self.depth -= 1
        if self.depth == 0:
            self._flush()
            self.done = True

    def handle_data(self, data):
        if self.depth and not self.skip and (self.in_p or not self.only_p):
            self.buf.append(data)


def extract_paragraphs(html: bytes, host: str) -> list[str]:
    parser = _Body(host)
    parser.feed(html.decode("utf-8", errors="replace"))
    parser.close()
    out, seen, total = [], set(), 0
    for line in parser.lines:
        if "@" in line or "저작권자" in line or line in seen:  # reporter e-mail, copyright footer, repeats
            continue
        seen.add(line)
        room = MAX_CHARS - total
        if room <= 0 or len(out) >= MAX_PARAGRAPHS:
            break
        out.append(line[:room])
        total += len(out[-1])
    return out


def _fetchable(url: str) -> str | None:
    """The host to fetch from, only for a plain https URL on an allowed host."""
    try:
        parts = urlsplit(url)
        if parts.scheme != "https" or parts.hostname not in ALLOWED_HOSTS:
            return None
        if parts.username is not None or parts.password is not None or parts.port is not None:
            return None
        return parts.hostname
    except ValueError:
        return None


class ArticleService:
    def __init__(self, client: httpx.AsyncClient, news: NewsService, clock):
        self.client, self.news, self.clock = client, news, clock
        self.cache: dict[str, tuple[datetime, Article]] = {}

    def _store(self, item_id: str, article: Article) -> None:
        now = self.clock()
        self.cache = {k: v for k, v in self.cache.items() if now - v[0] < CACHE_TTL}
        while len(self.cache) >= CACHE_MAX:
            self.cache.pop(next(iter(self.cache)))
        self.cache[item_id] = (now, article)

    async def _body(self, url: str) -> list[str]:
        host = _fetchable(url)
        if host is None:
            return []
        try:
            response = await asyncio.wait_for(
                self.client.get(url, headers={"User-Agent": USER_AGENT}, timeout=FETCH_TIMEOUT,
                                follow_redirects=False),
                FETCH_TIMEOUT)
            if response.status_code != 200 or len(response.content) > MAX_BYTES:
                return []
            return extract_paragraphs(response.content, host)
        except Exception as exc:  # TimeoutError included; never log the exception message or URL
            log.warning("article fetch failed: %s", type(exc).__name__)
            return []

    async def get(self, item_id: str) -> Article | None:
        item = self.news.find(item_id)
        if item is None or item.id is None or item.url is None:
            return None
        base = dict(id=item.id, kind=item.kind, source=item.source, title=item.title,
                    published_at=item.published_at, url=item.url, filing_type=item.filing_type)
        if item.kind == "FILING":
            return Article(**base, paragraphs=(), state="FILING")
        cached = self.cache.get(item.id)
        if cached is not None and self.clock() - cached[0] < CACHE_TTL:
            return cached[1]
        paragraphs = await self._body(item.url)
        if not paragraphs:  # failures are not cached: the next request retries
            return Article(**base, paragraphs=(), state="BODY_UNAVAILABLE")
        article = Article(**base, paragraphs=tuple(paragraphs), state="LIVE")
        self._store(item.id, article)
        return article
