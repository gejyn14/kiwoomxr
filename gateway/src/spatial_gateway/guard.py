"""Locks out a client after repeated wrong pairing tokens (the gateway can be reachable from the internet via Funnel)."""

import hmac
import logging
import time
from collections.abc import Callable

log = logging.getLogger(__name__)

_LOOPBACK = ("127.0.0.1", "::1")
_MAX_TRACKED = 10_000


def token_matches(expected: str, supplied: object) -> bool:
    if not isinstance(supplied, str):
        return False
    return hmac.compare_digest(expected.encode(), supplied.encode())


def client_key(peer: str | None, forwarded_for: str | None) -> str:
    """The client's address. X-Forwarded-For is trusted only from a loopback proxy (tailscale serve overwrites it)."""
    if peer in _LOOPBACK and forwarded_for:
        return forwarded_for.split(",")[-1].strip() or peer
    return peer or "unknown"


class PairingGuard:
    def __init__(self, token: str, max_failures: int = 5, window: float = 300.0, lockout: float = 900.0,
                 clock: Callable[[], float] = time.monotonic) -> None:
        self._token = token
        self._max = max_failures
        self._window = window
        self._lockout = lockout
        self._clock = clock
        self._failures: dict[str, list[float]] = {}
        self._locked: dict[str, float] = {}

    def check(self, client: str, supplied: object) -> bool:
        now = self._clock()
        until = self._locked.get(client)
        if until is not None:
            if now < until:
                return False
            del self._locked[client]
        if token_matches(self._token, supplied):
            self._failures.pop(client, None)
            return True
        recent = [t for t in self._failures.get(client, []) if now - t < self._window]
        recent.append(now)
        if len(recent) >= self._max:
            self._failures.pop(client, None)
            self._locked[client] = now + self._lockout
            log.warning("pairing locked for %s after %d wrong tokens", client[:64], len(recent))
        else:
            self._failures[client] = recent
        self._prune(now)
        return False

    def _prune(self, now: float) -> None:
        if len(self._failures) + len(self._locked) <= _MAX_TRACKED:
            return
        self._locked = {k: v for k, v in self._locked.items() if v > now}
        self._failures = {k: v for k, v in self._failures.items() if v and now - v[-1] < self._window}
