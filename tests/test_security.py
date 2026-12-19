"""Durcissement : cache de sessions, noms de profils, jonctions, suppression sûre."""
from __future__ import annotations

import json
import os
import subprocess
import tempfile
import unittest
from pathlib import Path
from threading import Thread
from unittest import mock

import engine
import usage


def make_junction(link: Path, target: Path) -> None:
    subprocess.run(["cmd", "/c", "mklink", "/J", str(link), str(target)],
                   check=True, capture_output=True)


class TempCase(unittest.TestCase):
    def setUp(self) -> None:
        holder = tempfile.TemporaryDirectory()
        self.addCleanup(holder.cleanup)
        self.root = Path(holder.name).resolve()
        self.profiles = self.root / "Profiles"
        self.profiles.mkdir()
        self.data = self.root / "data"
        for patcher in (mock.patch.object(engine, "PROFILES_DIR", self.profiles),
                        mock.patch.object(engine, "RUNTIME_DIR", self.data),
                        mock.patch.object(engine, "desktop_dir", return_value=self.root / "Desktop"),
                        mock.patch.object(usage, "_CACHE_FILE", self.data / "usage_cache.json")):
            patcher.start()
            self.addCleanup(patcher.stop)


class ProfileNameTests(unittest.TestCase):
    def test_rejects_traversal_and_reserved_names(self) -> None:
        for bad in ("", "..", ".", "a/b", "a\\b", "..\\x", "C:", "x:stream", "CON", "con.txt", "COM1",
                    "nul ", " lead", "trail.", "a" * 81, "tab\tname", "q?", None):
            self.assertFalse(engine.valid_profile_name(bad), repr(bad))

    def test_accepts_normal_names(self) -> None:
        for good in ("Compte 1", "work-2", "a" * 80, "Éloïse"):
            self.assertTrue(engine.valid_profile_name(good), good)


class JunctionTests(TempCase):
    def test_profile_junction_is_refused(self) -> None:
        outside = self.root / "outside"
        outside.mkdir()
        (outside / "keep.txt").write_text("x")
        make_junction(self.profiles / "evil", outside)
        with self.assertRaises(ValueError):
            engine.delete_profile("evil")
        with self.assertRaises(ValueError):
            engine.create_profile("evil")
        self.assertTrue((outside / "keep.txt").exists())

    def test_delete_never_follows_inner_junction(self) -> None:
        outside = self.root / "outside"
        outside.mkdir()
        (outside / "keep.txt").write_text("x")
        profile = engine.create_profile("Compte 1")
        (profile / "file.txt").write_text("y")
        make_junction(profile / "link", outside)
        engine.delete_profile("Compte 1")
        self.assertFalse(profile.exists())
        self.assertTrue((outside / "keep.txt").exists())

    def test_rename_refuses_junction_source(self) -> None:
        outside = self.root / "outside"
        outside.mkdir()
        make_junction(self.profiles / "evil", outside)
        with self.assertRaises(ValueError):
            engine.rename_profile("evil", "fine")
        self.assertTrue(outside.exists())


class SafeDeleteTests(TempCase):
    def test_profile_goes_through_recycle_folder_and_is_emptied(self) -> None:
        profile = engine.create_profile("Compte 1")
        (profile / "a.txt").write_text("secret")
        os.chmod(profile / "a.txt", 0o444)
        moved: list[Path] = []
        real = os.replace
        with mock.patch("os.replace", side_effect=lambda a, b: (moved.append(Path(b)), real(a, b))[1]):
            engine.delete_profile("Compte 1")
        self.assertEqual(moved[0].parent, engine.trash_dir())
        self.assertFalse(profile.exists())
        self.assertEqual(list(engine.trash_dir().iterdir()), [])

    def test_locked_leftovers_are_purged_later(self) -> None:
        profile = engine.create_profile("Compte 1")
        with mock.patch.object(engine, "_rmtree", side_effect=OSError("locked")):
            engine.delete_profile("Compte 1")
        self.assertFalse(profile.exists())
        self.assertEqual(len(list(engine.trash_dir().iterdir())), 1)
        engine.purge_trash()
        self.assertEqual(list(engine.trash_dir().iterdir()), [])

    def test_trash_junction_is_refused(self) -> None:
        outside = self.root / "outside"
        outside.mkdir()
        self.data.mkdir()
        make_junction(engine.trash_dir(), outside)
        engine.create_profile("Compte 1")
        with self.assertRaises(ValueError):
            engine.delete_profile("Compte 1")


class DpapiTests(unittest.TestCase):
    def test_entropy_is_required_to_unprotect(self) -> None:
        blob = usage._dpapi_protect(b"fake-token", usage._CACHE_ENTROPY)
        self.assertEqual(usage._dpapi_unprotect(blob, usage._CACHE_ENTROPY), b"fake-token")
        with self.assertRaises(OSError):
            usage._dpapi_unprotect(blob)
        with self.assertRaises(OSError):
            usage._dpapi_unprotect(blob, b"other")

    def test_error_text_has_no_secret(self) -> None:
        with self.assertRaises(OSError) as ctx:
            usage._dpapi_unprotect(b"not-a-blob-SECRET")
        self.assertNotIn("SECRET", str(ctx.exception))


class CacheTests(TempCase):
    def login(self) -> dict:
        return {"cookie_file": [1, 2, 3], "key": "", "account": ""}

    def setUp(self) -> None:
        super().setUp()
        self.keep_all = mock.patch.object(usage, "_prune", side_effect=lambda c: c)
        self.keep_all.start()
        self.addCleanup(mock.patch.stopall)

    def put(self, name: str, token: str) -> None:
        usage._cache_put_session(name, token, self.login())

    def test_session_is_not_stored_in_clear_and_round_trips(self) -> None:
        self.put("a", "sk-ant-FAKE-TOKEN")
        raw = usage._CACHE_FILE.read_text(encoding="utf-8")
        self.assertNotIn("FAKE-TOKEN", raw)
        self.assertEqual(json.loads(raw)["a"]["v"], 2)
        self.assertEqual(usage._entry_session(json.loads(raw)["a"]), "sk-ant-FAKE-TOKEN")

    def test_legacy_entry_without_entropy_still_reads(self) -> None:
        import base64
        blob = base64.b64encode(usage._dpapi_protect(b"old-token")).decode()
        self.assertEqual(usage._entry_session({"session": blob}), "old-token")

    def test_corrupt_cache_is_quarantined_and_recovered(self) -> None:
        usage._CACHE_FILE.parent.mkdir(parents=True)
        usage._CACHE_FILE.write_text('{"a": {"session": "tru', encoding="utf-8")
        self.put("a", "tok")
        self.assertEqual(usage._entry_session(json.loads(usage._CACHE_FILE.read_text())["a"]), "tok")
        self.assertTrue(usage._CACHE_FILE.with_suffix(".corrupt").exists())

    def test_non_object_cache_is_quarantined(self) -> None:
        usage._CACHE_FILE.parent.mkdir(parents=True)
        usage._CACHE_FILE.write_text("[1, 2]", encoding="utf-8")
        self.assertEqual(usage._load_cache_for_update(), {})
        self.assertFalse(usage._CACHE_FILE.exists())

    def test_binary_garbage_does_not_raise(self) -> None:
        usage._CACHE_FILE.parent.mkdir(parents=True)
        usage._CACHE_FILE.write_bytes(b"\xff\xfe\x00garbage")
        self.assertEqual(usage._load_cache(), {})
        self.assertEqual(usage._load_cache_for_update(), {})

    def test_failed_write_keeps_previous_file(self) -> None:
        self.put("a", "first")
        before = usage._CACHE_FILE.read_bytes()
        with mock.patch.object(Path, "replace", side_effect=OSError("denied")):
            self.put("a", "second")  # swallowed, as the cache is best effort
        self.assertEqual(usage._CACHE_FILE.read_bytes(), before)
        self.assertEqual([p.name for p in self.data.iterdir() if p.suffix not in (".json", ".lock")], [])

    def test_concurrent_writers_keep_every_entry(self) -> None:
        errors: list[BaseException] = []

        def worker(index: int) -> None:
            try:
                self.put(f"p{index}", f"tok{index}")
            except BaseException as exc:  # noqa: BLE001
                errors.append(exc)

        threads = [Thread(target=worker, args=(i,)) for i in range(6)]
        for t in threads:
            t.start()
        for t in threads:
            t.join()
        self.assertEqual(errors, [])
        cache = json.loads(usage._CACHE_FILE.read_text())
        self.assertEqual(sorted(cache), [f"p{i}" for i in range(6)])

    def test_recreated_profile_does_not_get_stale_session(self) -> None:
        self.keep_all.stop()
        profile = self.profiles / "Compte 1"
        (profile / "Network").mkdir(parents=True)
        (profile / "Network" / "Cookies").write_bytes(b"one")
        name = str(profile)
        login = usage._login_id(name)
        usage._cache_put_session(name, "old-token", login)
        self.assertEqual(usage._cache_get_session(name), "old-token")
        engine.delete_profile("Compte 1")
        (profile / "Network").mkdir(parents=True)
        (profile / "Network" / "Cookies").write_bytes(b"one")
        self.assertIsNone(usage._cache_get_session(name))
        usage.forget_removed_sessions()
        self.assertNotIn(name, json.loads(usage._CACHE_FILE.read_text()))


class PrivateFileTests(TempCase):
    def test_private_write_leaves_only_current_user_and_system(self) -> None:
        target = self.data / "private.json"
        engine._write_atomic(target, b"{}", private=True)
        listing = subprocess.run(["icacls", str(target)], capture_output=True, text=True).stdout
        for broad in ("Everyone", "BUILTIN\\Users", "Authenticated Users"):
            self.assertNotIn(broad, listing)
        self.assertIn(os.environ["USERNAME"], listing)
        self.assertEqual(target.read_bytes(), b"{}")


if __name__ == "__main__":
    unittest.main()
