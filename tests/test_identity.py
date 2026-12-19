"""Identité d'un compte : description, couleur, glyphe. Validation, stockage dans labels.json, sauvegarde des réglages."""
from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path
from unittest import mock

import backup

KEY = ("claude", "Perso")


def write(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(data)


class Registry:
    def read(self):
        return {}, {}

    def write(self, values, bar, gone):
        pass


class ValidationTests(unittest.TestCase):
    def test_note_is_one_short_line(self) -> None:
        self.assertEqual(backup.clean_note("  client   X,\n projet Y "), "client X, projet Y")
        self.assertEqual(len(backup.clean_note("a" * 200)), backup.NOTE_MAX)
        self.assertEqual(backup.clean_note(12), "")
        self.assertEqual(backup.clean_note("ok\x00"), "")

    def test_glyph_is_an_emoji_or_an_initial(self) -> None:
        for good in ("É", "A", "🦊", "👨\u200d👩\u200d👧", "❤\ufe0f"):
            self.assertEqual(backup.clean_glyph(good), good, good)
        for bad in ("", "  ", "a b", "x" * 9, "\n", None, 5):
            self.assertEqual(backup.clean_glyph(bad), "", repr(bad))

    def test_only_palette_colours(self) -> None:
        self.assertTrue(backup.identity_ok({"color": "sky"}))
        self.assertFalse(backup.identity_ok({"color": "#ff0000"}))
        self.assertFalse(backup.identity_ok({"color": "mauve"}))
        self.assertFalse(backup.identity_ok({}))
        self.assertFalse(backup.identity_ok({"note": "x", "extra": 1}))
        self.assertFalse(backup.identity_ok({"note": "x" * 81}))
        self.assertFalse(backup.identity_ok({"note": " double  espace"}))
        self.assertFalse(backup.identity_ok("sky"))

    def test_palette_is_hex(self) -> None:
        for name, value in backup.PALETTE.items():
            self.assertRegex(value, r"^#[0-9A-F]{6}$", name)


class BackendTests(unittest.TestCase):
    def setUp(self) -> None:
        import backend
        self.module = backend
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.file = Path(folder.name) / "labels.json"
        patch = mock.patch.object(backend, "LABELS", self.file)
        patch.start()
        self.addCleanup(patch.stop)
        self.backend = backend.Backend(lambda line: None)
        self.addCleanup(self.backend.actions.shutdown)
        self.said: list[tuple] = []
        self.backend.say = lambda *args: self.said.append(args)

    def saved(self) -> dict:
        return json.loads(self.file.read_text("utf-8"))

    def test_identity_is_saved_next_to_the_names_and_survives_a_reload(self) -> None:
        self.backend.rename(KEY, "Maison")
        self.backend.set_identity(KEY, {"note": "client X, projet Y", "color": "green", "glyph": "É"})
        self.assertEqual(self.saved(), {"claude|Perso": "Maison",
                                        "identity": {"claude|Perso": {"note": "client X, projet Y", "color": "green", "glyph": "É"}}})
        again = self.module.Backend(lambda line: None)
        self.addCleanup(again.actions.shutdown)
        self.assertEqual(again.label(KEY), "Maison")
        self.assertEqual(again.look(KEY), {"note": "client X, projet Y", "color": "green", "tint": "#009E73", "glyph": "É"})

    def test_renaming_keeps_the_identity_and_the_identity_keeps_the_name(self) -> None:
        self.backend.set_identity(KEY, {"color": "red"})
        self.backend.rename(KEY, "Autre")
        self.backend.set_identity(("codex", None), {"note": "perso"})
        data = self.saved()
        self.assertEqual(data["claude|Perso"], "Autre")
        self.assertEqual(set(data["identity"]), {"claude|Perso", "codex|"})

    def test_empty_fields_erase_and_nothing_left_drops_the_entry(self) -> None:
        self.backend.set_identity(KEY, {"note": "x", "color": "blue"})
        self.backend.set_identity(KEY, {"note": "", "color": "blue"})
        self.assertEqual(self.saved()["identity"]["claude|Perso"], {"color": "blue"})
        self.backend.set_identity(KEY, {})
        self.assertEqual(self.saved(), {})

    def test_invalid_input_is_refused_and_changes_nothing(self) -> None:
        self.backend.set_identity(KEY, {"note": "ok"})
        before = self.file.read_bytes()
        self.backend.set_identity(KEY, {"note": "autre", "color": "#123456"})
        self.backend.set_identity(KEY, {"note": "autre", "glyph": "trop long pour un glyphe"})
        self.assertEqual(self.file.read_bytes(), before)
        self.assertEqual([kind for _, kind in self.said[-2:]], ["error", "error"])

    def test_homonyms_and_unicode_stay_apart(self) -> None:
        self.backend.set_identity(("claude", "Équipe"), {"note": "façade — 日本語 🦊"})
        self.backend.set_identity(("codex", "Équipe"), {"note": "autre"})
        self.assertEqual(self.backend.look(("claude", "Équipe"))["note"], "façade — 日本語 🦊")
        self.assertEqual(self.backend.look(("codex", "Équipe"))["note"], "autre")
        self.assertEqual(self.backend.look(("claude", "equipe"))["note"], "")

    def test_old_file_without_identity_loads(self) -> None:
        self.file.write_text(json.dumps({"claude|Perso": "Maison"}), "utf-8")
        self.assertEqual(self.module.Backend.load_identity(), {})
        self.assertEqual(self.module.Backend.load_labels(), {"claude|Perso": "Maison"})

    def test_garbage_identity_is_ignored(self) -> None:
        self.file.write_text(json.dumps({"claude|Perso": "Maison", "identity": {
            "claude|Perso": {"color": "sky"}, "claude|Autre": {"color": "nope"}, "bidon|x": {"note": "a"}}}), "utf-8")
        self.assertEqual(self.module.Backend.load_identity(), {"claude|Perso": {"color": "sky"}})
        self.assertEqual(self.module.Backend.load_labels(), {"claude|Perso": "Maison"})


class BackupTests(unittest.TestCase):
    def setUp(self) -> None:
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.data = self.root / "data"
        self.data.mkdir()
        self.file = self.root / "reglages.json"

    def test_identity_goes_through_a_backup(self) -> None:
        (self.data / "labels.json").write_text(json.dumps({"claude|Perso": "Maison", "identity": {
            "claude|Perso": {"note": "client X", "color": "sky", "glyph": "🦊"}}}), "utf-8")
        backup.export(self.data, Registry(), "1", self.file)
        document = json.loads(self.file.read_text("utf-8"))
        self.assertEqual(document["identity"], {"claude|Perso": {"note": "client X", "color": "sky", "glyph": "🦊"}})
        self.assertEqual(document["labels"], {"claude|Perso": "Maison"})
        other = tempfile.TemporaryDirectory()
        self.addCleanup(other.cleanup)
        target = Path(other.name)
        (target / "labels.json").write_text(json.dumps({"codex|": "Boulot"}), "utf-8")
        todo, _, text = backup.preview(target, Registry(), self.file)
        self.assertIn("descriptions et couleurs", text.lower())
        backup.apply(target, Registry(), todo, write)
        self.assertEqual(json.loads((target / "labels.json").read_text("utf-8")), {
            "codex|": "Boulot", "claude|Perso": "Maison",
            "identity": {"claude|Perso": {"note": "client X", "color": "sky", "glyph": "🦊"}}})

    def test_invalid_entries_are_dropped_with_a_note(self) -> None:
        self.file.write_text(json.dumps({"format": backup.FORMAT, "version": 1, "identity": {
            "claude|Ok": {"color": "pink"}, "claude|Mal": {"color": "#fff"}, "claude|Long": {"note": "x" * 81}}}), "utf-8")
        wanted, notes = backup.load(self.file)
        self.assertEqual(wanted["identity"], {"claude|Ok": {"color": "pink"}})
        self.assertEqual(len(notes), 2)

    def test_merge_keeps_other_identities(self) -> None:
        (self.data / "labels.json").write_text(json.dumps({"identity": {"codex|": {"note": "garde"}}}), "utf-8")
        self.file.write_text(json.dumps({"format": backup.FORMAT, "version": 1,
                                         "identity": {"claude|Perso": {"color": "blue"}}}), "utf-8")
        todo, _, _ = backup.preview(self.data, Registry(), self.file)
        backup.apply(self.data, Registry(), todo, write)
        self.assertEqual(json.loads((self.data / "labels.json").read_text("utf-8"))["identity"],
                         {"codex|": {"note": "garde"}, "claude|Perso": {"color": "blue"}})


if __name__ == "__main__":
    unittest.main()
