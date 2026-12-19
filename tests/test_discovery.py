"""L'assistant de premier lancement : détection des applications, sans toucher aux profils."""
import tempfile
import unittest
from pathlib import Path

import discovery


def by_key(found):
    return {item["key"]: item for item in found}


class DetectTest(unittest.TestCase):
    def test_installed_and_missing_apps(self):
        found = by_key(discovery.detect(lambda key: Path("claude.exe") if key == "claude" else None,
                                        {"claude": ["Atelier"]}, None, Path("opencode.exe")))
        self.assertTrue(found["claude"]["installed"])
        self.assertEqual([a["name"] for a in found["claude"]["accounts"]], [None, "Atelier"])
        self.assertFalse(found["codex"]["installed"])
        self.assertEqual(found["codex"]["accounts"], [])
        self.assertIn("Codex", found["codex"]["hint"])
        self.assertFalse(found["antigravity"]["installed"])
        self.assertTrue(found["opencode"]["installed"])
        self.assertEqual(found["opencode"]["hint"], "")

    def test_uninstalled_app_hides_its_profiles(self):
        found = by_key(discovery.detect(lambda key: None, {"claude": ["Vieux"]}, None, None))
        self.assertEqual(found["claude"]["accounts"], [])
        self.assertNotEqual(found["claude"]["hint"], "")

    def test_search_error_means_not_installed(self):
        def broken(key):
            raise OSError("powershell absent")
        found = by_key(discovery.detect(broken, {}, Path("agy.exe"), None))
        self.assertFalse(found["claude"]["installed"])
        self.assertTrue(found["antigravity"]["installed"])

    def test_custom_labels(self):
        found = by_key(discovery.detect(lambda key: Path("x.exe"), {"codex": ["Pro"]}, None, None,
                                        lambda app, name: f"{app}:{name}"))
        self.assertEqual([a["label"] for a in found["codex"]["accounts"]], ["codex:None", "codex:Pro"])

    def test_four_apps_in_order(self):
        keys = [item["key"] for item in discovery.detect(lambda key: None, {}, None, None)]
        self.assertEqual(keys, ["claude", "codex", "antigravity", "opencode"])


class OpenCodeTest(unittest.TestCase):
    def test_path_wins(self):
        self.assertEqual(discovery.find_opencode(Path("nowhere"), lambda name: "C:/bin/opencode.exe"), Path("C:/bin/opencode.exe"))

    def test_install_folder(self):
        with tempfile.TemporaryDirectory() as home:
            exe = Path(home, ".opencode", "bin", "opencode.exe")
            exe.parent.mkdir(parents=True)
            exe.write_bytes(b"")
            self.assertEqual(discovery.find_opencode(Path(home), lambda name: None), exe)

    def test_absent(self):
        with tempfile.TemporaryDirectory() as home:
            self.assertIsNone(discovery.find_opencode(Path(home), lambda name: None))


if __name__ == "__main__":
    unittest.main()
