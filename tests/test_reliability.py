"""Supervision du moteur (ligne de vie) et contrôles avant l'ouverture d'un compte."""
from __future__ import annotations

import tempfile
import time
import unittest
from pathlib import Path
from unittest import mock

import backend
import engine
import preflight


class HeartbeatTests(unittest.TestCase):
    def make(self) -> tuple[backend.Backend, list[str]]:
        sent: list[str] = []
        instance = backend.Backend.__new__(backend.Backend)
        instance.emit, instance.last_beat = sent.append, 0.0
        return instance, sent

    def test_beats_after_the_delay_only(self) -> None:
        instance, sent = self.make()
        instance.beat(backend.BEAT_EVERY)
        instance.beat(backend.BEAT_EVERY + 1)
        self.assertEqual(sent, [backend.HEARTBEAT])
        instance.beat(2 * backend.BEAT_EVERY + 1)
        self.assertEqual(len(sent), 2)

    def test_the_beat_is_valid_json_the_app_can_skip(self) -> None:
        import json
        self.assertEqual(json.loads(backend.HEARTBEAT), {"beat": True})

    def test_beats_come_faster_than_the_app_gives_up(self) -> None:
        self.assertLess(backend.BEAT_EVERY * 3, 30)  # l'application attend 30 s


class PreflightTests(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = Path(tempfile.mkdtemp())
        self.addCleanup(lambda: __import__("shutil").rmtree(self.tmp, ignore_errors=True))

    def test_missing_app(self) -> None:
        with self.assertRaisesRegex(RuntimeError, "Claude est introuvable.*pas installée"):
            preflight.check_exe("Claude", None)

    def test_existing_exe_passes(self) -> None:
        exe = self.tmp / "app.exe"
        exe.write_bytes(b"")
        self.assertEqual(preflight.check_exe("Claude", exe), exe)

    def test_missing_profile_folder(self) -> None:
        with self.assertRaisesRegex(RuntimeError, "compte Alice est introuvable"):
            preflight.check_profile("Alice", self.tmp / "none")

    def test_read_only_profile_folder(self) -> None:
        with mock.patch("tempfile.TemporaryFile", side_effect=PermissionError(13, "Accès refusé")):
            with self.assertRaisesRegex(RuntimeError, "n'est pas modifiable.*Accès refusé"):
                preflight.check_profile("Alice", self.tmp)

    def test_writable_profile_folder_is_left_clean(self) -> None:
        preflight.check_profile("Alice", self.tmp)
        self.assertEqual(list(self.tmp.iterdir()), [])

    def test_not_enough_disk(self) -> None:
        usage = mock.Mock(free=100 * 1024 * 1024)
        with mock.patch("shutil.disk_usage", return_value=usage):
            with self.assertRaisesRegex(RuntimeError, "Espace disque insuffisant.*100 Mo.*500 Mo"):
                preflight.check_disk(self.tmp / "later" / "profile")

    def test_unmeasurable_disk_does_not_block(self) -> None:
        with mock.patch("shutil.disk_usage", side_effect=OSError):
            preflight.check_disk(self.tmp)

    def test_no_empty_profile_is_created_when_the_app_is_missing(self) -> None:
        folder = self.tmp / "Alice"
        with self.assertRaises(RuntimeError):
            preflight.check_launch("Claude", "Alice", None, folder)
        self.assertFalse(folder.exists())

    def test_launch_profile_stops_before_starting_anything(self) -> None:
        with mock.patch.object(engine, "_profile_path", return_value=self.tmp / "Bob"), \
                mock.patch.object(engine, "find_app_exe", return_value=None), \
                mock.patch("subprocess.Popen") as popen:
            with self.assertRaisesRegex(RuntimeError, "introuvable"):
                engine.launch_profile("Bob")
        popen.assert_not_called()
        self.assertFalse((self.tmp / "Bob").exists())

    def test_unlocked_profile_passes(self) -> None:
        preflight.check_unlocked("Alice", self.tmp)  # pas de lockfile
        (self.tmp / "lockfile").write_bytes(b"")
        preflight.check_unlocked("Alice", self.tmp)  # lockfile orphelin, ouvrable

    def test_locked_profile_gives_a_clear_message(self) -> None:
        (self.tmp / "lockfile").write_bytes(b"")
        with mock.patch("builtins.open", side_effect=PermissionError(13, "busy")):
            with self.assertRaisesRegex(RuntimeError, "déjà utilisé"):
                preflight.check_unlocked("Alice", self.tmp)

    def test_launch_refuses_a_locked_profile(self) -> None:
        exe = self.tmp / "app.exe"
        exe.write_bytes(b"")
        with mock.patch.object(preflight, "check_unlocked", side_effect=RuntimeError("déjà utilisé")):
            with self.assertRaisesRegex(RuntimeError, "déjà utilisé"):
                preflight.check_launch("Claude", "Alice", exe, self.tmp)


class StaleTests(unittest.TestCase):
    def test_label_is_dated_when_quota_is_old(self) -> None:
        self.assertEqual(backend.stale_label(0, 10_000, 900, True), time.strftime("Relevé à %H:%M le %d/%m", time.localtime(0)))

    def test_label_empty_when_recent(self) -> None:
        self.assertEqual(backend.stale_label(9_500, 10_000, 900, True), "")

    def test_label_dated_when_app_closed(self) -> None:
        self.assertNotEqual(backend.stale_label(9_999, 10_000, 900, False), "")


if __name__ == "__main__":
    unittest.main()
