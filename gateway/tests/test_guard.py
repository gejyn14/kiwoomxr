from spatial_gateway.guard import PairingGuard, client_key

TOKEN = "t" * 40


class Clock:
    def __init__(self):
        self.now = 0.0

    def __call__(self):
        return self.now


def guard(clock):
    return PairingGuard(TOKEN, max_failures=3, window=60.0, lockout=600.0, clock=clock)


def test_right_token_passes_and_wrong_token_fails():
    g = guard(Clock())
    assert g.check("a", TOKEN)
    assert not g.check("a", "nope")
    assert not g.check("a", None)


def test_repeated_failures_lock_the_client_even_with_the_right_token():
    clock = Clock()
    g = guard(clock)
    for _ in range(3):
        assert not g.check("a", "bad")
    assert not g.check("a", TOKEN)
    assert g.check("b", TOKEN)  # other clients are unaffected


def test_lock_expires():
    clock = Clock()
    g = guard(clock)
    for _ in range(3):
        g.check("a", "bad")
    clock.now = 599.0
    assert not g.check("a", TOKEN)
    clock.now = 601.0
    assert g.check("a", TOKEN)


def test_failures_outside_the_window_do_not_add_up():
    clock = Clock()
    g = guard(clock)
    g.check("a", "bad")
    g.check("a", "bad")
    clock.now = 61.0
    g.check("a", "bad")
    assert g.check("a", TOKEN)


def test_success_clears_earlier_failures():
    g = guard(Clock())
    g.check("a", "bad")
    g.check("a", "bad")
    assert g.check("a", TOKEN)
    g.check("a", "bad")
    g.check("a", "bad")
    assert g.check("a", TOKEN)


def test_client_key_trusts_forwarded_for_only_from_loopback():
    assert client_key("127.0.0.1", "203.0.113.9") == "203.0.113.9"
    assert client_key("::1", "198.51.100.1, 203.0.113.9") == "203.0.113.9"
    assert client_key("192.168.1.20", "203.0.113.9") == "192.168.1.20"
    assert client_key("127.0.0.1", None) == "127.0.0.1"
    assert client_key(None, None) == "unknown"
