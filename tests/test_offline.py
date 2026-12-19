"""Perte du réseau : valeurs gardées et datées, un seul état « hors connexion », reprise au retour."""
from __future__ import annotations

import time
import unittest
import urllib.error
from pathlib import Path
from unittest import mock

import backend
import engine
import main
import usage


def failing(name: str) -> usage.ProfileUsage:
    result = usage.ProfileUsage(name=name, quota_key="k-" + name)
    usage._set_usage_error(result, urllib.error.URLError("no network"))
    return result


def good(name: str, at: float) -> usage.ProfileUsage:
    return usage.ProfileUsage(name=name, ok=True, rows=[("7d", 40.0, "")], quota_key="k-" + name, checked_at=at)


class FakeNetwork:
    """Un relevé qui échoue tant que le réseau est coupé, puis réussit."""
    def __init__(self) -> None:
        self.up = False

    def __call__(self, name: str, path: Path) -> usage.ProfileUsage:
        return good(name, time.time()) if self.up else failing(name)


class OfflineTests(unittest.TestCase):
    def test_network_error_is_flagged_offline_and_temporary(self) -> None:
        result = failing("a")
        self.assertTrue(result.offline and result.temporary_error)

    def test_http_errors_are_not_offline(self) -> None:
        result = usage.ProfileUsage(name="a")
        usage._set_usage_error(result, urllib.error.HTTPError("u", 401, "x", {}, None))
        self.assertFalse(result.offline)

    def test_network_down_only_when_every_attempt_failed(self) -> None:
        self.assertTrue(usage.network_down([failing("a"), failing("b")]))
        self.assertFalse(usage.network_down([failing("a"), good("b", 1.0)]))
        self.assertFalse(usage.network_down([]))
        signed_out = usage.ProfileUsage(name="c", error="not signed in")  # n'a rien demandé
        self.assertTrue(usage.network_down([failing("a"), signed_out]))

    def test_fetch_fails_then_recovers(self) -> None:
        net = FakeNetwork()
        with mock.patch.object(usage, "_fetch_claude", net):
            down = usage.fetch_all([("a", Path("a")), ("b", Path("b"))], "claude")
            self.assertTrue(usage.network_down(down))
            net.up = True
            back = usage.fetch_all([("a", Path("a")), ("b", Path("b"))], "claude")
            self.assertFalse(usage.network_down(back))
            self.assertTrue(all(r.ok for r in back))

    def test_last_values_survive_an_outage_and_stay_flagged(self) -> None:
        app, key = engine.CLAUDE, (engine.CLAUDE, "a")
        before = good("a", time.time() - 600)
        with mock.patch.object(main, "_menu_usage", {key: (0.0, before)}):
            main._publish_usage(app, Path("."), None, {"a": failing("a")}, 1.0)
            kept = main._menu_usage[key][1]
        self.assertTrue(kept.ok and kept.offline)
        self.assertEqual(kept.rows, before.rows)
        self.assertEqual(kept.checked_at, before.checked_at)

    def test_age_text(self) -> None:
        now = time.time()
        self.assertIn("il y a 12 min", backend.stale_text(now - 750, now, False))
        self.assertTrue(backend.stale_text(now - 750, now, True).endswith("hors connexion"))
        self.assertIn("il y a 3 h", backend.ago(3 * 3600 + 5))

    def make(self, offline: bool, reachable: bool) -> backend.Backend:
        instance = backend.Backend.__new__(backend.Backend)
        instance.fetching, instance.offline = False, offline
        instance.probe = lambda: reachable
        instance.next_fetch = 0.0
        return instance

    def test_offline_fetch_waits_for_the_probe(self) -> None:
        instance = self.make(True, False)
        with mock.patch.object(backend.threading, "Thread") as thread:
            instance.fetch()
        thread.assert_not_called()
        self.assertFalse(instance.fetching)
        self.assertLessEqual(instance.next_fetch - time.monotonic(), backend.OFFLINE_RETRY_SECONDS)

    def test_fetched_message_sets_and_clears_offline(self) -> None:
        instance = self.make(False, True)
        instance.next_fetch, instance.last_fetch = time.monotonic() + 300, None
        instance.handle("fetched", True)
        self.assertTrue(instance.offline)
        self.assertLessEqual(instance.next_fetch - time.monotonic(), backend.OFFLINE_RETRY_SECONDS)
        instance.handle("fetched", False)
        self.assertFalse(instance.offline)


if __name__ == "__main__":
    unittest.main()
