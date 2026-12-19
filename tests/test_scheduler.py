import json
import tempfile
import unittest
from pathlib import Path

import scheduler


class Clock:
    def __init__(self, now=1_000_000.0):
        self.now = now

    def __call__(self):
        return self.now


def write(path, data):
    path.write_bytes(data)


class Fixture(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.TemporaryDirectory()
        self.addCleanup(self.dir.cleanup)
        self.path = Path(self.dir.name) / "scheduled.json"
        self.clock = Clock()
        self.sent, self.told, self.is_busy = [], [], False
        self.outcome = ("done", "message envoyé")
        self.make()

    def make(self):
        def run(task):
            self.sent.append((task["app"], task["session"], task["message"]))
            return self.outcome

        self.plan = scheduler.Scheduler(self.path, write, self.clock, run, lambda t: self.is_busy, self.told.append)

    def add(self, delay=60, **more):
        order = {"app": "claude", "name": "Alice", "session": "s1", "title": "Projet", "message": "continue",
                 "at": self.clock.now + delay, **more}
        return self.plan.add(order)


class Scheduling(Fixture):
    def test_nothing_runs_before_the_time(self):
        self.add(60)
        self.clock.now += 59
        self.plan.run_due()
        self.assertEqual(self.sent, [])

    def test_runs_once_at_the_time(self):
        self.add(60)
        self.clock.now += 61
        self.plan.run_due()
        self.plan.run_due()
        self.assertEqual(self.sent, [("claude", "s1", "continue")])
        self.assertEqual(self.plan.state()[0]["status"], "done")
        self.assertEqual(len(self.told), 1)

    def test_message_is_wiped_after_the_run_and_never_exposed(self):
        self.add(10)
        self.assertNotIn("continue", json.dumps(self.plan.state()))
        self.clock.now += 11
        self.plan.run_due()
        self.assertNotIn("continue", self.path.read_text("utf-8"))

    def test_late_task_is_missed_not_run(self):
        self.add(60)
        self.clock.now += 60 + scheduler.GRACE + 1  # PC en veille
        self.plan.run_due()
        self.assertEqual(self.sent, [])
        self.assertEqual(self.plan.state()[0]["status"], "missed")

    def test_missed_after_restart(self):
        self.add(60)
        self.clock.now += 3600
        self.make()  # Quotax redémarre
        self.plan.run_due()
        self.assertEqual(self.sent, [])
        self.assertEqual(self.plan.state()[0]["status"], "missed")

    def test_survives_restart_before_the_time(self):
        self.add(60)
        self.make()
        self.clock.now += 61
        self.plan.run_due()
        self.assertEqual(len(self.sent), 1)

    def test_cancel(self):
        task_id, _ = self.add(60)
        self.assertTrue(self.plan.cancel(task_id))
        self.clock.now += 61
        self.plan.run_due()
        self.assertEqual(self.sent, [])
        self.assertEqual(self.plan.state()[0]["status"], "cancelled")
        self.assertEqual(self.told, [])

    def test_busy_account_waits_then_runs(self):
        self.add(10)
        self.clock.now += 11
        self.is_busy = True
        self.plan.run_due()
        self.assertEqual(self.sent, [])
        self.is_busy = False
        self.clock.now += 20
        self.plan.run_due()
        self.assertEqual(len(self.sent), 1)

    def test_busy_too_long_becomes_missed(self):
        self.add(10)
        self.is_busy = True
        self.clock.now += 10 + scheduler.GRACE + 5
        self.plan.run_due()
        self.assertEqual(self.plan.state()[0]["status"], "missed")

    def test_crash_during_send_is_unknown_and_never_resent(self):
        self.add(10)
        self.clock.now += 11
        task = self.plan.tick()  # marqué « running » sur le disque, puis plantage
        self.assertEqual(task["status"], "running")
        self.make()
        self.assertEqual(self.plan.state()[0]["status"], "unknown")
        self.clock.now += 5
        self.plan.run_due()
        self.assertEqual(self.sent, [])
        self.assertNotIn("continue", self.path.read_text("utf-8"))

    def test_runner_exception_is_unknown(self):
        def boom(task):
            raise RuntimeError("x")

        self.plan.runner = boom
        self.add(10)
        self.clock.now += 11
        self.plan.run_due()
        self.assertEqual(self.plan.state()[0]["status"], "unknown")

    def test_failure_is_reported(self):
        self.outcome = ("failed", "quota épuisé")
        self.add(10)
        self.clock.now += 11
        self.plan.run_due()
        self.assertEqual(self.plan.state()[0]["detail"], "quota épuisé")
        self.assertEqual(self.told[0]["status"], "failed")

    def test_only_one_runs_at_a_time(self):
        self.add(10)
        self.add(10, session="s2")
        self.clock.now += 11
        first = self.plan.tick()
        self.assertIsNotNone(first)
        self.assertIsNone(self.plan.tick())

    def test_old_finished_tasks_are_forgotten(self):
        self.add(10)
        self.clock.now += 11
        self.plan.run_due()
        self.clock.now += scheduler.KEEP + 1
        self.plan.tick()
        self.assertEqual(self.plan.state(), [])


class Validation(Fixture):
    def test_refusals(self):
        for more in ({"app": "antigravity"}, {"session": " "}, {"message": ""}, {"message": "x" * 5000},
                     {"at": -1}, {"at": "demain"}, {"at": True}):
            task_id, error = self.add(60, **more)
            self.assertEqual(task_id, "")
            self.assertTrue(error, more)

    def test_account_check_can_refuse(self):
        self.plan.check = lambda task: "Conversation introuvable pour ce compte."
        self.assertEqual(self.add(60)[1], "Conversation introuvable pour ce compte.")
        self.assertEqual(self.plan.state(), [])

    def test_forget_only_finished(self):
        task_id, _ = self.add(60)
        self.assertFalse(self.plan.forget(task_id))
        self.plan.cancel(task_id)
        self.assertTrue(self.plan.forget(task_id))


class Commands(unittest.TestCase):
    def test_official_cli_without_permission_bypass(self):
        claude = scheduler.build_command("claude", "abc")
        self.assertEqual(claude, ["claude", "-p", "--resume", "abc"])
        self.assertEqual(scheduler.build_command("codex", "abc"), ["codex", "exec", "resume", "abc", "-"])
        for part in claude + scheduler.build_command("codex", "abc"):
            self.assertNotIn("dangerously", part)

    def test_classify(self):
        self.assertEqual(scheduler.classify("claude", 0, "")[0], "done")
        self.assertEqual(scheduler.classify("claude", 1, "Please log in")[1], "connexion expirée")
        self.assertEqual(scheduler.classify("claude", 1, "Usage limit reached")[1], "quota épuisé")
        self.assertEqual(scheduler.classify("claude", 1, "No conversation found")[1], "conversation introuvable")
        self.assertEqual(scheduler.classify("codex", 3, "???"), ("failed", "échec (code 3)"))


class Listing(unittest.TestCase):
    def test_claude_sessions(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp) / "projects" / "C--demo"
            folder.mkdir(parents=True)
            lines = [{"type": "user", "cwd": "C:/demo/site", "message": {"role": "user", "content": "Ajoute une page contact"}}]
            (folder / "aaa.jsonl").write_text("\n".join(json.dumps(l) for l in lines), "utf-8")
            (folder / "bbb.jsonl").write_text("pas du json\n", "utf-8")
            found = {s["id"]: s for s in scheduler.claude_sessions(Path(tmp))}
            self.assertEqual(found["aaa"]["title"], "Ajoute une page contact")
            self.assertEqual(found["aaa"]["cwd"], "C:/demo/site")
            self.assertEqual(found["bbb"]["title"], "bbb")

    def test_codex_sessions(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp) / "sessions" / "2026" / "12" / "01"
            folder.mkdir(parents=True)
            meta = {"type": "session_meta", "payload": {"id": "u-1", "cwd": "C:/demo/api"}}
            (folder / "rollout-2026-12-01T10-00-00-u-1.jsonl").write_text(json.dumps(meta), "utf-8")
            self.assertEqual(scheduler.codex_sessions(Path(tmp)),
                             [{"id": "u-1", "title": "api", "cwd": "C:/demo/api", "at": scheduler.codex_sessions(Path(tmp))[0]["at"]}])

    def test_missing_folders(self):
        self.assertEqual(scheduler.claude_sessions(Path("Z:/nulle/part")), [])
        self.assertEqual(scheduler.codex_sessions(Path("Z:/nulle/part")), [])


if __name__ == "__main__":
    unittest.main()
