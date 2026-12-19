"""Messages planifiés : reprendre une conversation d'un compte à une heure donnée.

Le message part par la ligne de commande officielle (`claude -p --resume`, `codex exec resume`),
jamais par des frappes simulées dans une fenêtre. Les tâches sont gardées dans data/scheduled.json :
un redémarrage de Quotax ne les perd pas.

Règles de sûreté :
- une tâche passe à « running » sur le disque AVANT l'envoi ; après un crash, elle devient « unknown »
  et n'est jamais renvoyée à l'aveugle ;
- une tâche dont l'heure est passée de plus de GRACE secondes (PC en veille, Quotax fermé) devient
  « missed » : elle est montrée, pas exécutée en retard ;
- le texte du message est effacé du fichier dès que la tâche est terminée, et n'apparaît jamais dans
  l'état envoyé à l'interface ni dans les alertes ;
- aucune permission n'est approuvée à la place de l'utilisateur.

Ce module ne lance rien de lui-même : l'horloge, le lanceur et le test « compte occupé » lui sont donnés.
"""
from __future__ import annotations

import json
import os
import subprocess
import threading
import time
import uuid
from pathlib import Path

GRACE = 120            # secondes de retard tolérées ; au-delà, la tâche est « manquée »
KEEP = 30 * 86400      # une tâche terminée reste visible 30 jours
KEEP_MAX = 50
TIMEOUT = 15 * 60      # un envoi sans réponse après ce temps a un résultat inconnu
MAX_MESSAGE = 4000
CLI = {"claude": "claude", "codex": "codex"}
LIVE = ("planned", "running")
LABELS = {"planned": "planifié", "running": "en cours", "done": "envoyé", "failed": "échec",
          "missed": "manqué", "unknown": "résultat inconnu", "cancelled": "annulé"}
NO_WINDOW = 0x08000000


def build_command(app: str, session: str, exe: str | None = None) -> list[str]:
    """Commande officielle de reprise ; le message arrive sur l'entrée standard (jamais sur la ligne de
    commande : ni visible dans la liste des processus, ni interprété par un .cmd). Aucune option ne
    contourne les permissions."""
    if app == "claude":
        return [exe or CLI[app], "-p", "--resume", session]
    if app == "codex":
        return [exe or CLI[app], "exec", "resume", session, "-"]
    raise ValueError(app)


def classify(app: str, code: int, error: str) -> tuple[str, str]:
    """(statut, raison courte en français) d'après la sortie d'erreur ; le contenu n'est pas gardé."""
    low = error.lower()
    if code == 0:
        return "done", "message envoyé"
    if any(word in low for word in ("login", "log in", "logged in", "unauthorized", "401", "authentication", "sign in")):
        return "failed", "connexion expirée"
    if any(word in low for word in ("rate limit", "usage limit", "quota", "429", "limit reached")):
        return "failed", "quota épuisé"
    if any(word in low for word in ("no conversation found", "session not found", "no session", "not found")):
        return "failed", "conversation introuvable"
    if any(word in low for word in ("network", "econn", "timed out", "getaddrinfo", "connection")):
        return "failed", "réseau indisponible"
    return "failed", f"échec (code {code})"


def real_runner(task: dict, env: dict, exe: str | None = None) -> tuple[str, str]:
    """Lance la CLI et rend (statut, raison). Un délai dépassé laisse un résultat inconnu."""
    command = build_command(task["app"], task["session"], exe)
    try:
        done = subprocess.run(command, cwd=task.get("cwd") or None, env=env, input=task["message"].encode("utf-8"),
                              stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, timeout=TIMEOUT,
                              creationflags=NO_WINDOW if os.name == "nt" else 0)
    except subprocess.TimeoutExpired:
        return "unknown", "pas de réponse : vérifie la conversation avant de renvoyer"
    except FileNotFoundError:
        return "failed", f"{CLI[task['app']]} est introuvable"
    except OSError:
        return "failed", "lancement impossible"
    return classify(task["app"], done.returncode, done.stderr.decode("utf-8", "replace"))


class Scheduler:
    """clock() : secondes depuis 1970. runner(task) -> (statut, raison). busy(task) -> bool.
    notify(task) est appelé une fois par tâche terminée. check(task) -> raison d'erreur ou ""."""

    def __init__(self, path: Path, write, clock=time.time, runner=None, busy=None, notify=None, check=None) -> None:
        self.path, self.write, self.clock = path, write, clock
        self.runner = runner or (lambda task: ("failed", "aucun lanceur"))
        self.busy = busy or (lambda task: False)
        self.notify = notify or (lambda task: None)
        self.check = check or (lambda task: "")
        self.tasks: list[dict] = []
        self.lock = threading.RLock()
        self.load()

    # --- Disque --- #
    def load(self) -> None:
        try:
            data = json.loads(self.path.read_text("utf-8"))
        except (OSError, ValueError):
            return
        if not isinstance(data, list):
            return
        for task in data:
            if isinstance(task, dict) and isinstance(task.get("id"), str) and task.get("status") in LABELS:
                self.tasks.append(task)
        recovering = False
        for task in self.tasks:
            if task["status"] == "running":
                # Plantage pendant l'envoi : on ne sait pas s'il est parti. Jamais renvoyé tout seul.
                task.update(status="unknown", message="", detail="Quotax s'est arrêté pendant l'envoi : vérifie la conversation")
                recovering = True
        if recovering:
            self.save()

    def save(self) -> None:
        try:
            self.path.parent.mkdir(parents=True, exist_ok=True)
            self.write(self.path, json.dumps(self.tasks, ensure_ascii=False, indent=1).encode("utf-8"))
        except OSError:
            pass

    # --- Actions de l'utilisateur --- #
    def _add(self, order: dict) -> tuple[str, str]:
        """Rend (id, "") ou ("", erreur en français)."""
        app, session = order.get("app"), order.get("session")
        message, at = order.get("message"), order.get("at")
        if app not in CLI:
            return "", "Seuls Claude et Codex peuvent recevoir un message planifié."
        if not isinstance(session, str) or not session.strip():
            return "", "Choisis une conversation."
        if not isinstance(message, str) or not message.strip():
            return "", "Écris le message à envoyer."
        if len(message) > MAX_MESSAGE:
            return "", "Le message est trop long."
        if isinstance(at, bool) or not isinstance(at, (int, float)):
            return "", "Choisis une heure."
        now = self.clock()
        if at < now:
            return "", "Cette heure est déjà passée."
        task = {"id": uuid.uuid4().hex[:10], "app": app, "name": order.get("name") or None, "session": session.strip(),
                "title": str(order.get("title") or "")[:80], "cwd": str(order.get("cwd") or ""), "message": message,
                "at": float(at), "when": "reset" if order.get("when") == "reset" else "time", "status": "planned",
                "detail": "", "created": now}
        problem = self.check(task)
        if problem:
            return "", problem
        self.tasks.append(task)
        self.save()
        return task["id"], ""

    def _cancel(self, task_id: str) -> bool:
        for task in self.tasks:
            if task["id"] == task_id and task["status"] == "planned":
                self.finish(task, "cancelled", "annulé", notify=False)
                return True
        return False

    def _forget(self, task_id: str) -> bool:
        """Retire une tâche terminée de la liste."""
        before = len(self.tasks)
        self.tasks = [t for t in self.tasks if not (t["id"] == task_id and t["status"] not in LIVE)]
        if len(self.tasks) != before:
            self.save()
        return len(self.tasks) != before

    def add(self, order: dict) -> tuple[str, str]:
        with self.lock:
            return self._add(order)

    def cancel(self, task_id: str) -> bool:
        with self.lock:
            return self._cancel(task_id)

    def forget(self, task_id: str) -> bool:
        with self.lock:
            return self._forget(task_id)

    def tick(self) -> dict | None:
        with self.lock:
            return self._tick()

    def state(self) -> list[dict]:
        with self.lock:
            return self._state()

    # --- Boucle --- #
    def finish(self, task: dict, status: str, detail: str, notify: bool = True) -> None:
        with self.lock:
            task.update(status=status, detail=detail, message="", finished=self.clock())  # le texte ne reste pas sur le disque
            self.save()
            if notify:
                self.notify(task)

    def _tick(self) -> dict | None:
        """À appeler souvent. Rend la tâche prête à partir (déjà marquée « running ») ou None.
        Les tâches en retard sont marquées manquées, les anciennes sont oubliées."""
        now = self.clock()
        ready = None
        for task in self.tasks:
            if task["status"] != "planned" or now < task["at"]:
                continue
            if now - task["at"] > GRACE:
                self.finish(task, "missed", "manqué : Quotax ou le PC n'était pas actif à l'heure prévue")
            elif ready is None and not self.running() and not self.busy(task):
                ready = task
        if ready is not None:
            ready.update(status="running", started=now)
            self.save()  # sur le disque avant l'envoi : voir l'en-tête
        self.prune(now)
        return ready

    def running(self) -> bool:
        return any(task["status"] == "running" for task in self.tasks)

    def execute(self, task: dict) -> None:
        """Envoie (peut durer) puis note le résultat. Une exception inattendue laisse « résultat inconnu »."""
        try:
            status, detail = self.runner(task)
        except Exception:  # noqa: BLE001 - quoi qu'il arrive, ne jamais renvoyer
            status, detail = "unknown", "erreur inattendue : vérifie la conversation avant de renvoyer"
        self.finish(task, status if status in ("done", "failed", "unknown") else "unknown", detail)

    def run_due(self) -> None:
        """tick puis execute, dans le même fil (pratique pour les tests)."""
        task = self.tick()
        if task is not None:
            self.execute(task)

    def prune(self, now: float) -> None:
        old = [t for t in self.tasks if t["status"] not in LIVE and now - t.get("finished", t["at"]) > KEEP]
        finished = [t for t in self.tasks if t["status"] not in LIVE]
        extra = finished[:-KEEP_MAX] if len(finished) > KEEP_MAX else []
        drop = {id(t) for t in old + extra}
        if drop:
            self.tasks = [t for t in self.tasks if id(t) not in drop]
            self.save()

    def _state(self) -> list[dict]:
        """Ce que voit l'interface : jamais le texte du message."""
        return [{"id": t["id"], "app": t["app"], "name": t["name"], "title": t["title"], "at": t["at"],
                 "when": t["when"], "status": t["status"], "label": LABELS[t["status"]], "detail": t["detail"]}
                for t in sorted(self.tasks, key=lambda t: t["at"])]


# --- Conversations récentes --- #
def _lines(path: Path, limit: int = 64 * 1024):
    try:
        with open(path, "rb") as handle:
            chunk = handle.read(limit)
    except OSError:
        return
    for raw in chunk.splitlines():
        try:
            item = json.loads(raw.decode("utf-8", "replace"))
        except ValueError:
            continue
        if isinstance(item, dict):
            yield item


def _words(text: str) -> str:
    return " ".join(text.split())[:70]


def claude_sessions(config: Path, limit: int = 25) -> list[dict]:
    """Conversations de Claude Code (<config>/projects/*/<id>.jsonl), les plus récentes d'abord."""
    found = []
    try:
        files = [f for f in (config / "projects").glob("*/*.jsonl") if f.is_file()]
    except OSError:
        return []
    for file in sorted(files, key=lambda f: f.stat().st_mtime, reverse=True)[:limit]:
        cwd, title = "", ""
        for item in _lines(file):
            cwd = cwd or (item.get("cwd") if isinstance(item.get("cwd"), str) else "")
            if item.get("type") == "summary" and isinstance(item.get("summary"), str):
                title = _words(item["summary"])
            message = item.get("message")
            if not title and item.get("type") == "user" and isinstance(message, dict) and isinstance(message.get("content"), str):
                title = _words(message["content"])
            if cwd and title:
                break
        found.append({"id": file.stem, "title": title or Path(cwd).name or file.stem[:8], "cwd": cwd, "at": file.stat().st_mtime})
    return found


def codex_sessions(home: Path, limit: int = 25) -> list[dict]:
    """Conversations de Codex (<home>/sessions/**/rollout-*-<id>.jsonl)."""
    found = []
    try:
        files = list((home / "sessions").rglob("rollout-*.jsonl"))
    except OSError:
        return []
    for file in sorted(files, key=lambda f: f.stat().st_mtime, reverse=True)[:limit]:
        for item in _lines(file, 16 * 1024):
            payload = item.get("payload")
            if item.get("type") == "session_meta" and isinstance(payload, dict) and isinstance(payload.get("id"), str):
                cwd = payload.get("cwd") if isinstance(payload.get("cwd"), str) else ""
                found.append({"id": payload["id"], "title": Path(cwd).name or payload["id"][:8], "cwd": cwd, "at": file.stat().st_mtime})
            break
    return found
