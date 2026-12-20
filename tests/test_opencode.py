import json
import sqlite3
import tempfile
import time
import unittest
from pathlib import Path
from unittest import mock

import activity
import opencode

SCHEMA = """CREATE TABLE session_v2 (id text PRIMARY KEY, project_id text NOT NULL, parent_id text,
 directory text NOT NULL, title text, tokens_input integer DEFAULT 0 NOT NULL, tokens_output integer DEFAULT 0 NOT NULL,
 tokens_reasoning integer DEFAULT 0 NOT NULL, time_created integer NOT NULL, time_updated integer NOT NULL,
 time_busy integer, time_idle integer, time_archived integer, time_suspended integer)"""
NOW = time.time()


def ms(seconds_ago: float) -> int:
    return int((NOW - seconds_ago) * 1000)


def make(folder: Path, rows: list[tuple]) -> Path:
    path = folder / "opencode.db"
    db = sqlite3.connect(path)
    db.execute(SCHEMA)
    db.executemany("INSERT INTO session_v2 (id, project_id, parent_id, directory, tokens_input, tokens_output,"
                   " tokens_reasoning, time_created, time_updated, time_busy, time_idle, time_archived)"
                   " VALUES (?,?,?,?,?,?,?,?,?,?,?,?)", rows)
    db.commit()
    db.close()
    return path


class OpenCodeTests(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.folder = Path(self.tmp.name)

    def test_busy_idle_and_projects(self) -> None:
        path = make(self.folder, [
            ("a", "p", None, "C:/work/demo-app", 10, 20, 5, ms(30), ms(2), ms(10), ms(60), None),   # occupÃ©e
            ("b", "p", None, "C:/work/other", 1, 1, 0, ms(30), ms(600 + 100), ms(900), ms(700), None),  # finie
            ("c", "p", None, "C:/work/old", 0, 0, 0, ms(99999), ms(90000), ms(95000), ms(94000), None),  # trop vieille
            ("d", "p", None, "C:/work/gone", 0, 0, 0, ms(30), ms(2), ms(10), ms(60), ms(1)),         # archivÃ©e
            ("e", "p", "a", "C:/work/demo-app", 0, 0, 0, ms(30), ms(2), ms(10), ms(60), None),      # sous-agent
            ("f", "p", None, "C:/work/stuck", 0, 0, 0, ms(5000), ms(4000), ms(4500), None, None),   # occupÃ©e mais muette
        ])
        info = opencode.read(path, NOW)
        self.assertEqual(info["busy"], 1)
        self.assertEqual(info["idle"], 2)  # b, et f : occupée mais muette, donc plus au travail
        self.assertEqual(info["projects"], ["demo-app"])

    def test_tokens_of_today_only(self) -> None:
        path = make(self.folder, [("a", "p", None, "x", 10, 20, 5, ms(5), ms(5), None, None, None),
                                  ("b", "p", None, "x", 1000, 0, 0, ms(3 * 86400), ms(5), None, None, None)])
        self.assertEqual(opencode.read(path, NOW)["tokens"], 35)

    def test_never_writes(self) -> None:
        path = make(self.folder, [("a", "p", None, "x", 0, 0, 0, ms(5), ms(5), ms(2), None, None)])
        before = path.read_bytes()
        opencode.read(path, NOW)
        self.assertEqual(path.read_bytes(), before)
        db = sqlite3.connect(path.as_uri() + "?mode=ro", uri=True)
        with self.assertRaises(sqlite3.OperationalError):
            db.execute("DELETE FROM session_v2")
        db.close()

    def test_missing_or_other_schema(self) -> None:
        self.assertIsNone(opencode.read(self.folder / "none.db", NOW))
        other = self.folder / "other.db"
        db = sqlite3.connect(other)
        db.execute("CREATE TABLE session (id text)")
        db.commit()
        db.close()
        self.assertIsNone(opencode.read(other, NOW))

    def test_watch_only_reads_when_running(self) -> None:
        path = make(self.folder, [("a", "p", None, "x", 0, 0, 0, ms(5), ms(5), ms(2), None, None)])
        app = opencode.OpenCode(path)
        app.watch({1: (0, "explorer.exe")}, lambda pid: None)
        self.assertIsNone(app.refresh())
        app.watch({7: (1, "opencode-cli.exe")}, lambda pid: Path("C:/x/opencode-cli.exe"))
        self.assertEqual(app.refresh()["busy"], 1)
        self.assertEqual(app.exe, Path("C:/x/opencode-cli.exe"))


class TerminalTests(unittest.TestCase):
    def test_codex_cli_counts_launchers_once(self) -> None:
        running = {10: (1, "codex.exe"), 11: (10, "codex.exe"), 12: (1, "codex.exe"), 13: (1, "chatgpt.exe")}
        self.assertEqual(activity.codex_terminal(running), 2)

    def test_codex_app_helpers_are_not_terminals(self) -> None:
        running = {20: (1, "chatgpt.exe"), 21: (20, "codex.exe"), 22: (20, "codex.exe")}
        self.assertEqual(activity.codex_terminal(running), 0)

    def test_claude_terminal_sessions_not_in_accounts(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            home, profiles = Path(tmp) / "home", Path(tmp) / "profiles"
            sessions = home / ".claude" / "sessions"
            sessions.mkdir(parents=True)
            for pid, status in ((100, "busy"), (101, "idle"), (102, "waiting"), (103, "idle")):
                (sessions / f"{pid}.json").write_text(json.dumps({"status": status}), "utf-8")
            running = {100: (1, "claude.exe"), 101: (1, "claude.exe"), 102: (1, "claude.exe"), 103: (1, "claude.exe")}
            paths = {100: Path("C:/Users/x/.local/bin/claude.exe"), 101: profiles / "A" / "claude-data" / "claude.exe",
                     102: Path("C:/Users/x/AppData/claude-data/claude.exe"), 103: None}
            terminal: dict = {}
            with mock.patch.object(Path, "home", return_value=home), \
                    mock.patch.object(activity, "image_path", side_effect=lambda pid: paths[pid]):
                counts = activity.claude_sessions(profiles, running, terminal)
            self.assertEqual(terminal, {"busy": 1})
            self.assertEqual(counts["A"]["idle"], 1)
            self.assertEqual(counts[None]["waiting"], 1)


if __name__ == "__main__":
    unittest.main()
