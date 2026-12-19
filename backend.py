"""Moteur de Quotax.exe : lit les quotas, ouvre et ferme les comptes.

Dialogue avec l'application par lignes JSON : commandes sur l'entrée, état sur la sortie.

    python backend.py                                  lancé par Quotax.exe
    python backend.py --sign-in <claude|codex> <nom>   connexion, dans une console

Les profils sont ceux de ce dossier ou, s'il n'en a pas, ceux de l'installation du Bureau.
Pour imposer un dossier : variable AI_MULTI_INSTANCE_HOME.
"""
from __future__ import annotations

import ctypes
import json
import os
import re
import shutil
import subprocess
import sys
import threading
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from queue import Empty, SimpleQueue

HERE = Path(__file__).resolve().parent
BEAT_EVERY = 5.0  # secondes ; l'application relance le moteur après 30 s de silence
HEARTBEAT = '{"beat":true}'
HOME_VAR = "AI_MULTI_INSTANCE_HOME"


def _known_folder(csidl: int) -> str:
    buffer = ctypes.create_unicode_buffer(260)
    return buffer.value if ctypes.windll.shell32.SHGetFolderPathW(None, csidl, None, 0, buffer) == 0 else ""


def _has_profiles(folder: Path) -> bool:
    return any(any((folder / name).glob("*/")) for name in ("ClaudeProfiles", "CodexProfiles"))


def _prepare_environment() -> Path:
    # Un profil Claude isolé redéfinit LOCALAPPDATA pour ses processus enfants. Lancée depuis
    # son terminal, la fenêtre chercherait sinon l'instance principale au mauvais endroit.
    local = _known_folder(0x1C)
    if not local or ".localappdata" in local.lower():
        local = str(Path.home() / "AppData" / "Local")
    os.environ["LOCALAPPDATA"] = local
    home = os.environ.pop(HOME_VAR, "")
    if not home:
        desktop = Path(_known_folder(0x10) or Path.home() / "Desktop") / "ai-multi-instance"
        home = str(desktop if not _has_profiles(HERE) and _has_profiles(desktop) else HERE)
    return Path(home).resolve()


DATA_HOME = _prepare_environment()
sys.path.insert(0, str(HERE))
os.environ[HOME_VAR] = str(DATA_HOME)
import activity  # noqa: E402
import alerts  # noqa: E402
import diagnostic  # noqa: E402
import discovery  # noqa: E402
import backup  # noqa: E402
import history  # noqa: E402
import opencode  # noqa: E402
import relaunch  # noqa: E402
import scheduler  # noqa: E402
import engine  # noqa: E402
import main as manager  # noqa: E402
import usage  # noqa: E402

del os.environ[HOME_VAR]  # ne pas le transmettre aux applications lancées

QUOTA_SECONDS = 300
SCAN_SECONDS = 15
ACTIVITY_SECONDS = 2
# Mode économie (sur batterie ou à la demande) : relevés plus espacés, mêmes informations.
SAVING_QUOTA_SECONDS = 900
SAVING_SCAN_SECONDS = 45
SAVING_ACTIVITY_SECONDS = 6
HIDDEN_SECONDS = 90  # sans fenêtre et sans travail depuis ce temps : le compte tourne pour rien en arrière-plan
UPDATE_SECONDS = 6 * 3600  # une requête à GitHub, sans rien y envoyer
AGY = ("antigravity", None)
OC = ("opencode", None)
TERM = ("terminal", None)  # sessions Claude Code et Codex CLI lancées hors d'une fenêtre
DISPLAY = {"claude": "Claude", "codex": "Codex", "antigravity": "Antigravity", "opencode": "OpenCode", "terminal": "Terminal"}
LABELS = engine.RUNTIME_DIR / "labels.json"  # noms d'affichage ; les dossiers des profils ne bougent pas
Key = tuple  # (clé de l'application, nom du profil ou None pour l'instance principale)

ERRORS = {
    "not signed in": "non connecté",
    "login data locked — close the instance and reload": "session verrouillée : ferme cette fenêtre puis actualise",
    "login data unreadable": "session illisible",
    "session expired or invalid — sign in again": "session expirée",
    "access denied": "accès refusé",
    "too many requests — try again later": "trop de requêtes, nouvel essai bientôt",
    "network unavailable": "réseau indisponible",
}

OFFLINE_RETRY_SECONDS = 30  # hors connexion : une sonde légère toutes les 30 s, relevé complet dès que le réseau revient

UPDATE_ERRORS = {
    "The download": "Le téléchargement a échoué ou ne correspond pas à l'original.",
    "Could not reach": "GitHub est injoignable.",
    "This release cannot": "Cette version ne peut pas être vérifiée.",
    "The release archive": "L'archive de cette version est incomplète.",
    "Could not write": "Le dossier de Quotax est protégé en écriture.",
    "A file could not": "Un fichier est utilisé par un autre programme.",
}


def pace(saving: bool) -> dict[str, int]:
    """Secondes entre deux passages : activité, scan des fenêtres, relevé des quotas."""
    if saving:
        return {"activity": SAVING_ACTIVITY_SECONDS, "scan": SAVING_SCAN_SECONDS, "quota": SAVING_QUOTA_SECONDS}
    return {"activity": ACTIVITY_SECONDS, "scan": SCAN_SECONDS, "quota": QUOTA_SECONDS}


def stale_label(checked_at: float, now: float, every: int, opened: bool) -> str:
    """« Relevé à HH:MM » quand la valeur a plus de deux périodes de relevé ou que l'application est fermée."""
    if opened and now - checked_at <= 2 * every:
        return ""
    return time.strftime("Relevé à %H:%M le %d/%m", time.localtime(checked_at))


def update_error(text: str) -> str:
    for start, french in UPDATE_ERRORS.items():
        if text.startswith(start):
            return french + " Rien n'a changé."
    return text  # cas rares, avec un dossier à regarder : garder le message exact


def remaining(used: float) -> int:
    return round(max(0, min(100, 100 - used)))


def countdown(iso: str) -> str:
    seconds = usage._reset_seconds(iso)
    return "" if seconds is None else span(seconds)


def span(seconds: float) -> str:
    if seconds <= 0:
        return "maintenant"
    hours, minutes = divmod(int(seconds) // 60, 60)
    days, hours = divmod(hours, 24)
    if days:
        return f"{days} j {hours} h"
    return f"{hours} h {minutes:02d}" if hours else f"{max(1, minutes)} min"


def window_label(label: str) -> str:
    return label[:-1] + "j" if label.endswith("d") and label[:-1].isdigit() else label


def ago(seconds: float) -> str:
    if seconds < 60:
        return "à l'instant"
    if seconds < 3600:
        return f"il y a {int(seconds // 60)} min"
    if seconds < 86400:
        return f"il y a {int(seconds // 3600)} h"
    return f"il y a {int(seconds // 86400)} j"


def stale_text(checked_at: float, now: float, offline: bool) -> str:
    """Âge d'un relevé plus vieux que prévu ; dit aussi quand c'est la faute du réseau."""
    text = time.strftime("Relevé à %H:%M le %d/%m", time.localtime(checked_at)) + f" ({ago(now - checked_at)})"
    return text + ", hors connexion" if offline else text


class Backend:
    def __init__(self, emit) -> None:
        self.emit = emit
        self.messages: SimpleQueue = SimpleQueue()
        self.actions = ThreadPoolExecutor(max_workers=1)  # engine garde une application « courante » globale
        self.scan_lock = threading.Lock()
        self.running: dict[Key, list[int]] = {}  # processus de chaque compte ouvert
        self.labels = self.load_labels()
        self.identity = self.load_identity()
        self.icons: dict[str, str] = {}  # application -> fichier où lire son icône
        self.work: dict[Key, dict[str, int]] = {}  # sessions busy / waiting / idle de chaque compte
        self.agy = activity.Antigravity(os.environ["LOCALAPPDATA"], engine.RUNTIME_DIR / "antigravity.json")
        self.opencode = opencode.OpenCode()
        self.history = history.History(engine.RUNTIME_DIR / "quota-history.jsonl")
        self.alerts = alerts.Alerts(engine.RUNTIME_DIR / "alerts.json", engine._write_atomic)
        self.codex_main: str | None = None
        self.sending = ThreadPoolExecutor(max_workers=1)  # un message planifié à la fois, sans bloquer la boucle
        self.plans = scheduler.Scheduler(engine.RUNTIME_DIR / "scheduled.json", engine._write_atomic,
                                         runner=self.send_planned, busy=self.plan_busy, notify=self.plan_done, check=self.plan_check)
        self.session_list: dict = {"app": "", "name": None, "items": []}
        self.interrupted = False
        # Fermer pour de bon un compte dont la fenêtre est fermée mais qui tourne encore en arrière-plan.
        self.options_file = engine.RUNTIME_DIR / "options.json"
        self.close_hidden = self.load_options().get("close_hidden", True) is not False
        self.hidden_since: dict[Key, float] = {}
        self.offer_relaunch = self.load_options().get("offer_relaunch", True) is not False
        self.updates = relaunch.Relaunch()  # comptes ouverts avant une mise à jour de Claude ou Codex
        self.checking_update: set[str] = set()
        self.baseline: set[str] = set()  # applications dont l'exécutable installé a déjà été lu une fois
        self.shown: set[int] = set()
        self.fetching = False
        self.offline = False  # le dernier relevé a échoué partout faute de réseau
        self.probe = usage.reachable
        self.saving = False  # l'îlot demande le mode économie (batterie, économie d'énergie ou choix de l'utilisateur)
        self.next_fetch = self.next_scan = self.next_check = 0.0
        self.update = {"version": "", "url": "", "auto": False, "step": ""}  # step : checking, installing, ready
        self.last_fetch: float | None = None
        self.status = {"text": "", "level": "info", "id": 0}
        self.question: dict | None = None
        self.answer = None
        self.sent = ""
        self.restored = 0  # change à chaque restauration de réglages : l'interface relit le registre
        self.last_beat = 0.0
        self.diagnostic: dict | None = None  # {"summary": [...], "text": "..."}, rempli à la demande
        self.diagnosing = False
        self.discovery: list | None = None  # l'assistant de premier lancement, rempli à la demande
        self.discovering = False

    def pace(self, name: str) -> int:
        return pace(self.saving)[name]

    def set_saving(self, on: bool) -> None:
        if on == self.saving:
            return
        self.saving = on
        self.agy.every = self.pace("quota")
        now = time.monotonic()  # ramener les échéances déjà posées à la nouvelle cadence
        self.next_fetch = min(self.next_fetch, now + self.pace("quota"))
        self.next_scan = min(self.next_scan, now + self.pace("scan"))

    def say(self, text: str, level: str = "info") -> None:
        self.messages.put(("status", text, level))

    # --- Lecture --- #
    def rows(self) -> list[Key]:
        rows: list[Key] = []
        for app in engine.APPS.values():
            names = [p.name for p in engine.list_profiles(DATA_HOME / app.profiles_dirname)]
            rows.append((app.key, None))
            rows += [(app.key, name) for name in sorted(names, key=str.casefold)
                     if app is not engine.CODEX or name != self.codex_main]
        return rows

    def result(self, key: Key) -> usage.ProfileUsage | None:
        name = self.codex_main if key == ("codex", None) else key[1]
        entry = manager._menu_usage.get((engine.APPS[key[0]], name))
        return entry[1] if entry else None

    @staticmethod
    def load_labels() -> dict[str, str]:
        try:
            data = json.loads(LABELS.read_text("utf-8"))
        except (OSError, ValueError):
            return {}
        return {k: v for k, v in data.items() if isinstance(v, str) and v} if isinstance(data, dict) else {}

    @staticmethod
    def load_identity() -> dict[str, dict]:
        """Description, couleur et glyphe par compte, rangés dans labels.json sous « identity »."""
        try:
            data = json.loads(LABELS.read_text("utf-8"))
        except (OSError, ValueError):
            return {}
        raw = data.get("identity") if isinstance(data, dict) else None
        return {k: v for k, v in raw.items() if backup.account_key(k) and backup.identity_ok(v)} if isinstance(raw, dict) else {}

    def look(self, key: Key) -> dict:
        found = self.identity.get(f"{key[0]}|{key[1] or ''}", {})
        color = found.get("color", "")
        return {"note": found.get("note", ""), "color": color, "tint": backup.PALETTE.get(color, ""), "glyph": found.get("glyph", "")}

    def alias(self, key: Key) -> str:
        return self.labels.get(f"{key[0]}|{key[1] or ''}", "")

    def label(self, key: Key) -> str:
        return self.alias(key) or self.original(key)

    def original(self, key: Key) -> str:
        if key == AGY:
            return "Antigravity"
        if key[0] in ("opencode", "terminal"):
            return DISPLAY[key[0]]
        if key[1] is not None:
            return key[1]
        return f"Principal, {self.codex_main}" if key[0] == "codex" and self.codex_main else "Principal"

    def targets(self, app: engine.App) -> tuple[Path, str | None, dict]:
        root = DATA_HOME / app.profiles_dirname
        profile = engine.main_codex_profile(root) if app is engine.CODEX else None
        return root, profile, manager._usage_targets(app, root, [p.name for p in engine.list_profiles(root)], profile)

    def restore_quotas(self) -> None:
        """Affiche tout de suite les derniers quotas connus, avant la première requête."""
        for app in engine.APPS.values():
            try:
                root, profile, targets = self.targets(app)
                manager._publish_usage(app, root, profile, usage.load_quotas(app.key, targets), float("-inf"))
            except (OSError, RuntimeError, ValueError):
                pass

    def fetch(self) -> None:
        if self.fetching:
            return
        if self.offline and not self.probe():  # toujours rien : ne pas relancer toutes les requêtes
            self.next_fetch = time.monotonic() + OFFLINE_RETRY_SECONDS
            return
        self.fetching = True
        self.next_fetch = time.monotonic() + self.pace("quota")

        seen: list = []

        def one(app: engine.App) -> None:
            try:
                root, profile, targets = self.targets(app)
                names, started = list(targets), time.monotonic()
                for index, result in usage.fetch_as_ready(list(targets.values()), app.key):
                    seen.append(result)
                    manager._publish_usage(app, root, profile, {names[index]: result}, started)
            except (OSError, RuntimeError, ValueError):
                self.say(f"Quotas {app.display} illisibles, nouvel essai dans 5 min.", "error")

        def both() -> None:
            threads = [threading.Thread(target=one, args=(app,), daemon=True) for app in engine.APPS.values()]
            for thread in threads:
                thread.start()
            for thread in threads:
                thread.join()
            self.messages.put(("fetched", usage.network_down(seen)))

        threading.Thread(target=both, daemon=True).start()

    @staticmethod
    def instances() -> dict:
        """Qui est ouvert. Lu toute la journée : demandé à Windows directement, sans lancer PowerShell."""
        def direct(*apps: engine.App) -> list[tuple]:
            by_name = {app.exe_name.lower(): app for app in apps}
            return [(by_name[name], pid, path, command) for pid, name, path, command in activity.details(set(by_name))]

        try:
            return engine.all_running_instances(direct)
        except OSError:
            return engine.all_running_instances()

    def scan(self) -> None:
        self.next_scan = time.monotonic() + self.pace("scan")

        def work() -> None:
            with self.scan_lock:
                try:
                    found = self.instances()
                    codex_main = engine.main_codex_profile(DATA_HOME / engine.CODEX.profiles_dirname)
                except (OSError, RuntimeError):
                    return
                backup = engine.backup_dir(engine.CLAUDE)
                running = {(app.key, name): pids for app, (names, _) in found.items() for name, pids in names.items()}
                running |= {(app.key, None): pids for app, (_, pids) in found.items() if pids}
                self.messages.put(("scanned", running, codex_main, backup is not None and backup.is_dir()))

        threading.Thread(target=work, daemon=True).start()

    def check_update(self) -> None:
        """Cherche une version plus récente, sans jamais l'installer d'elle-même."""
        self.next_check = time.monotonic() + UPDATE_SECONDS
        if self.update["step"]:
            return
        self.update = {**self.update, "step": "checking"}
        threading.Thread(target=lambda: self.messages.put(("release", engine.newest_release())), daemon=True).start()

    def install_update(self) -> None:
        if self.update["step"] or not self.update["auto"]:
            return
        self.update = {**self.update, "step": "installing"}

        def work() -> None:
            try:
                engine.apply_release_update()
            except RuntimeError as error:
                self.say(update_error(str(error)), "error")
                self.messages.put(("installed", ""))
            else:
                self.messages.put(("installed", "ready"))  # l'application redémarre

        self.actions.submit(work)  # jamais pendant l'ouverture ou la fermeture d'un compte

    def find_icons(self) -> None:
        """Les icônes des applications installées : le logo du paquet Windows, sinon celui du programme."""
        icons = {AGY[0]: str(self.agy.exe)} if self.agy.installed else {}
        if self.opencode.exe is not None:
            icons[OC[0]] = str(self.opencode.exe)  # sans exe connu : icône générique
        for app in engine.APPS.values():
            try:
                exe = engine.find_app_exe(app=app)
            except (OSError, RuntimeError, subprocess.SubprocessError):
                exe = None
            if exe is not None:
                logo = exe.parent.parent / "Assets" / "Square44x44Logo.targetsize-64_altform-unplated.png"
                icons[app.key] = str(logo if logo.is_file() else exe)
        self.messages.put(("icons", icons))

    def watch(self) -> None:
        """Toutes les 2 s : qui travaille, et les quotas d'Antigravity quand ils sont dus."""
        codex: dict[Key, activity.CodexTasks] = {}
        reading: threading.Thread | None = None
        programs = {app.exe_name.lower() for app in engine.APPS.values()}
        opened: set[int] | None = None
        while True:
            try:
                now = activity.processes()
                clients = {pid for pid, (_, name) in now.items() if name in programs}
                if opened is not None and clients != opened:
                    self.messages.put(("changed",))  # une fenêtre vient de s'ouvrir ou de se fermer
                opened = clients
                terminal: dict[str, int] = {}
                work: dict[Key, dict[str, int]] = {
                    ("claude", name): counts for name, counts in activity.claude_sessions(
                        DATA_HOME / engine.CLAUDE.profiles_dirname, now, terminal).items()}
                other = activity.codex_terminal(now)
                if terminal or other:
                    work[TERM] = {"busy": terminal.get("busy", 0), "waiting": terminal.get("waiting", 0),
                                  "idle": terminal.get("idle", 0), "unknown": other}
                self.opencode.watch(now, activity.image_path)
                info = self.opencode.refresh()
                if info is not None:
                    work[OC] = {"busy": info["busy"], "waiting": 0, "idle": info["idle"]}
                if self.opencode.exe is not None and OC[0] not in self.icons:
                    self.messages.put(("icons", {**self.icons, OC[0]: str(self.opencode.exe)}))
                for key in [key for key in self.running if key[0] == "codex"]:
                    home = (engine.codex_main_home() if key[1] is None
                            else DATA_HOME / engine.CODEX.profiles_dirname / key[1] / ".codex")
                    busy = codex.setdefault(key, activity.CodexTasks(home)).busy()
                    work[key] = {"busy": busy, "waiting": 0, "idle": 0 if busy else 1}
                self.agy.watch(now)
                if self.agy.pids:
                    busy = self.agy.busy()
                    work[AGY] = {"busy": busy, "waiting": 0, "idle": 0 if busy else 1}
                if self.agy.installed and self.agy.due() and (reading is None or not reading.is_alive()):
                    reading = threading.Thread(target=self.agy.read, args=(now,), daemon=True)
                    reading.start()
                try:
                    shown = activity.windowed()
                except OSError:
                    shown = None
                self.messages.put(("work", work, shown))
            except (OSError, RuntimeError, ValueError):
                pass  # un fichier a changé pendant la lecture : on recommence au prochain passage
            time.sleep(self.pace("activity"))

    def load_options(self) -> dict:
        try:
            saved = json.loads(self.options_file.read_text("utf-8"))
        except (OSError, ValueError):
            return {}
        return saved if isinstance(saved, dict) else {}

    def set_close_hidden(self, on: bool) -> None:
        self.close_hidden = on
        self.hidden_since.clear()
        try:
            engine._write_atomic(self.options_file, json.dumps({**self.load_options(), "close_hidden": on}).encode("utf-8"))
        except OSError:
            pass

    def set_offer_relaunch(self, on: bool) -> None:
        self.offer_relaunch = on
        try:
            engine._write_atomic(self.options_file, json.dumps({**self.load_options(), "offer_relaunch": on}).encode("utf-8"))
        except OSError:
            pass

    def reap(self, shown: set[int], now: float) -> None:
        """Un compte dont on a fermé la fenêtre peut rester ouvert, caché dans la zone de notification.
        Sans fenêtre et sans session au travail ni en attente depuis HIDDEN_SECONDS, il est fermé pour de bon :
        ses processus ne prennent plus de mémoire. Une session qui travaille le garde ouvert."""
        candidates = {key: pids for key, pids in self.running.items()}
        if self.agy.pids:
            candidates[AGY] = list(self.agy.pids)
        for key in list(self.hidden_since):
            if key not in candidates:
                del self.hidden_since[key]
        if not self.close_hidden:
            return
        for key, pids in candidates.items():
            counts = self.working(key)
            if set(pids) & shown or counts["busy"] or counts["waiting"]:
                self.hidden_since.pop(key, None)
                continue
            since = self.hidden_since.setdefault(key, now)
            if now - since < HIDDEN_SECONDS:
                continue
            del self.hidden_since[key]
            self.close_background(key)

    def close_background(self, key: Key) -> None:
        label = self.label(key)

        def work() -> str:
            if key == AGY:
                for pid in list(self.agy.pids):
                    subprocess.run(["taskkill", "/PID", str(pid), "/T", "/F"], capture_output=True, creationflags=engine.NO_WINDOW)
            else:
                engine.close_instances(engine.APPS[key[0]], None if key[1] is None else [key[1]])
            self.next_scan = 0.0
            return f"{label} tournait en arrière-plan sans fenêtre : fermé pour libérer la mémoire"

        if key != AGY:
            self.run_action(key[0], f"Fermeture de {label}, resté en arrière-plan…", work)
            return

        def job() -> None:
            try:
                self.say(work(), "ok")
            except (OSError, subprocess.SubprocessError) as error:
                self.say(str(error), "error")

        self.actions.submit(job)

    def opened(self, key: Key) -> bool:
        if key == AGY:
            return bool(self.agy.pids)
        if key == OC:
            return bool(self.opencode.pids)
        if key == TERM:
            return any(self.work.get(TERM, {}).get(name, 0) for name in ("busy", "waiting", "idle", "unknown"))
        return key in self.running

    def working(self, key: Key) -> dict:
        counts = self.work.get(key) if self.opened(key) else None
        return {"busy": 0, "waiting": 0, "idle": 0, "unknown": 0, **(counts or {})}

    def antigravity(self) -> dict:
        limits, opened = self.agy.current(), bool(self.agy.pids)
        issue = "" if limits else self.agy.issue or ("" if opened else "ouvre Antigravity pour lire ses quotas")
        old = limits and (not opened or time.time() - self.agy.checked_at > 2 * self.pace("quota"))
        return {
            "app": AGY[0], "icon": self.icons.get(AGY[0], ""), "name": None, "label": self.label(AGY), "original": self.original(AGY),
            "short": self.label(AGY), **self.look(AGY), "pids": self.agy.pids, "running": opened,
            "loading": opened and not limits and not issue, "issue": issue, "signed_out": False,
            "stale": stale_label(self.agy.checked_at, time.time(), self.pace("quota"), opened) if old else "",
            "limits": [{"group": limit["group"], "label": limit["label"], "left": limit["left"], "main": True,
                        "reset": span(limit["resets"] - time.time()) if limit["resets"] else "",
                        "pace": self.history.pace(alerts.name_of(AGY), limit["group"], limit["label"], time.time())}
                       for limit in limits],
            **self.working(AGY),
        }

    def extra(self, key: Key) -> dict:
        """OpenCode (sans quota) et les sessions de terminal : une carte sans limites, qui dit pourquoi."""
        info = self.opencode.info or {} if key == OC else {}
        opened = self.opened(key)
        if key == OC:
            issue = "pas de quota" if opened and self.opencode.info is not None else (
                "activité illisible" if opened else "ouvre OpenCode pour voir ses sessions")
            note = info.get("tokens", 0)
            detail = f"{note} jetons des sessions du jour" if note else ""
        else:
            issue, detail = "Claude Code et Codex CLI lancés dans un terminal", ""
        return {
            "app": key[0], "icon": self.icons.get(key[0], ""), "name": None, "label": self.label(key),
            "original": self.original(key), "short": self.label(key), "pids": self.opencode.pids if key == OC else [],
            "running": opened, "loading": False, "issue": issue, "detail": detail, "signed_out": False, "stale": "",
            "limits": [], "projects": info.get("projects", []), **self.working(key),
        }

    def account(self, key: Key) -> dict:
        result = self.result(key)
        ok = result is not None and result.ok
        issue = "" if result is None or ok else ERRORS.get(result.error, result.error or "quota illisible")
        if result is not None and not ok and result.offline:
            issue = "hors connexion"  # une seule cause, dite sans alarme
        old = ok and time.time() - result.checked_at > 2 * self.pace("quota")
        return {
            "app": key[0], "name": key[1], "label": self.label(key), "original": self.original(key),
            "pids": self.running.get(key, []), **self.look(key),
            "icon": self.icons.get(key[0], ""),
            "short": self.alias(key) or key[1] or (self.codex_main if key[0] == "codex" else None) or engine.APPS[key[0]].display,
            "running": key in self.running, "loading": result is None, "issue": issue,
            "signed_out": bool(result is not None and result.login_issue),
            "stale": stale_text(result.checked_at, time.time(), self.offline) if old else "",
            "limits": [{"label": window_label(name), "left": remaining(used), "reset": countdown(reset),
                        "main": name[:-1].isdigit(),
                        "pace": self.history.pace(alerts.name_of(key), "", window_label(name), time.time()) if name[:-1].isdigit() else None}
                       for name, used, reset in result.rows] if ok else [],
            **self.working(key),
        }

    def state(self) -> dict:
        rows = self.rows()
        fresh = ("Lecture des quotas" if self.fetching and self.last_fetch is None else
                 "Relevé " + ago(time.monotonic() - self.last_fetch) if self.last_fetch is not None else "")
        if self.offline:
            fresh = "Hors connexion"
        return {"version": engine.MANAGER_VERSION, "update": self.update, "history": str(self.history.path), "close_hidden": self.close_hidden, "restored": self.restored, "offer_relaunch": self.offer_relaunch, "saving": self.saving, "fresh": fresh, "offline": self.offline, "fetching": self.fetching, "interrupted": self.interrupted, "status": self.status,
                "question": self.question, "diagnostic": self.diagnostic, "diagnosing": self.diagnosing, "discovery": self.discovery, "alerts": self.alerts.state(time.time()), "plans": self.plans.state(), "sessions": self.session_list,
                "apps": [{"key": app.key, "display": app.display,
                          "accounts": [self.account(key) for key in rows if key[0] == app.key]}
                         for app in engine.APPS.values()]
                + ([{"key": AGY[0], "display": "Antigravity", "accounts": [self.antigravity()]}]
                   if self.agy.installed else [])
                + ([{"key": OC[0], "display": "OpenCode", "accounts": [self.extra(OC)]}]
                   if self.opencode.installed else [])
                + ([{"key": TERM[0], "display": "Terminal", "accounts": [self.extra(TERM)]}]
                   if self.opened(TERM) else [])}

    def alert_quotas(self) -> None:
        now = time.time()
        for key in self.rows():
            result = self.result(key)
            if result is None:
                continue
            if result.ok:
                limits = []
                for name, used, reset in result.rows:
                    if name[:-1].isdigit():
                        seconds = usage._reset_seconds(reset)
                        limits.append({"group": "", "label": window_label(name), "left": remaining(used),
                                       "resets": 0 if seconds is None else now + seconds})
                self.alerts.quotas(key, self.label(key), limits, result.checked_at, now)
                self.history.record(alerts.name_of(key), limits, result.checked_at)
            if result.ok or result.login_issue:
                self.alerts.login(key, self.label(key), bool(result.login_issue), now)
        if self.agy.limits:
            self.alerts.quotas(AGY, self.label(AGY), self.agy.limits, self.agy.checked_at, now)
            self.history.record(alerts.name_of(AGY), self.agy.limits, self.agy.checked_at)

    # --- Boucle --- #
    def run(self) -> None:
        threading.Thread(target=self.restore_quotas, daemon=True).start()
        threading.Thread(target=self.watch, daemon=True).start()
        threading.Thread(target=self.find_icons, daemon=True).start()
        while True:
            try:
                self.handle(*self.messages.get(timeout=self.pace("activity")))
                while True:
                    self.handle(*self.messages.get_nowait())
            except Empty:
                pass
            now = time.monotonic()
            if now >= self.next_scan:
                self.scan()
            if now >= self.next_fetch or self.reset_passed(now):
                self.fetch()
            if now >= self.next_check:
                self.check_update()
            self.plan_tick()
            self.alert_quotas()
            state = json.dumps(self.state(), ensure_ascii=False)
            if state != self.sent:
                self.sent = state
                self.emit(state)
                self.last_beat = now
            else:
                self.beat(now)

    def beat(self, now: float) -> None:
        """Une ligne de vie si rien n'a été dit depuis BEAT_EVERY s : l'application en déduit que la boucle tourne."""
        if now - self.last_beat >= BEAT_EVERY:
            self.last_beat = now
            self.emit(HEARTBEAT)

    def reset_passed(self, now: float) -> bool:
        """Une limite vient de se remettre à zéro : relire sans attendre les 5 minutes."""
        if self.last_fetch is None or now - self.last_fetch < 60:
            return False
        left = [usage._reset_seconds(reset) for key in self.rows() if (result := self.result(key))
                for _, _, reset in result.rows]
        return any(seconds is not None and seconds <= 0 for seconds in left)

    def handle(self, kind: str, *data) -> None:
        if kind == "status":
            self.status = {"text": data[0], "level": data[1], "id": self.status["id"] + 1}
        elif kind == "scanned":
            self.running, self.codex_main, self.interrupted = data
            self.track_updates()
        elif kind == "icons":
            self.icons = data[0]
        elif kind == "work":
            self.work, now = data[0], time.time()
            for key in [*self.rows(), AGY]:
                self.alerts.sessions(key, self.label(key), self.working(key) if self.opened(key) else None, now)
            if data[1] is not None:
                self.reap(data[1], time.monotonic())
        elif kind == "fetched":
            self.fetching, self.last_fetch = False, time.monotonic()
            self.offline = bool(data[0]) if data else False
            if self.offline:
                self.next_fetch = min(self.next_fetch, self.last_fetch + OFFLINE_RETRY_SECONDS)
        elif kind == "release":
            version, url, auto = data[0] or ("", "", False)
            if not version and self.update["version"]:
                version, url, auto = (self.update[name] for name in ("version", "url", "auto"))  # hors ligne : la garder
            self.update = {"version": version, "url": url, "auto": auto, "step": ""}
        elif kind == "installed":
            self.update = {**self.update, "step": data[0]}
        elif kind == "sessions":
            self.session_list = {"app": data[0], "name": data[1], "items": data[2]}
        elif kind == "discovered":
            self.discovery, self.discovering = data[0], False
        elif kind == "diagnosed":
            self.diagnostic, self.diagnosing = data[0], False
        elif kind == "ask":
            self.question, self.answer = data
        elif kind == "refresh":
            self.next_fetch = self.next_scan = 0.0
        elif kind == "changed":
            self.next_scan = 0.0
        elif kind == "command":
            self.command(data[0])

    def command(self, order: dict) -> None:
        kind, app_key, name = order.get("do"), order.get("app"), order.get("name")
        if kind == "refresh":
            self.agy.next_read = 0.0
            self.handle("refresh")
        elif kind == "scan":
            self.next_scan = 0.0
        elif kind == "answer" and self.answer is not None:
            answer, self.question, self.answer = self.answer, None, None
            answer(order.get("ok") is True)
        elif kind == "alerts" and order.get("set") == "try":
            self.alerts.push("done", (app_key, name), "Voilà à quoi ressemble une alerte", time.time())
        elif kind == "alerts":
            self.alerts.change(order, time.time())
        elif kind == "saver":
            self.set_saving(order.get("value") is True)
        elif kind == "close_hidden":
            self.set_close_hidden(order.get("value") is True)
        elif kind == "offer_relaunch":
            self.set_offer_relaunch(order.get("value") is True)
        elif kind == "backup":
            self.backup(str(order.get("set")), str(order.get("path") or ""))
        elif kind == "history" and order.get("set") == "clear":
            self.history.clear()
            self.say("Historique effacé", "ok")
        elif kind == "sessions":
            self.list_sessions(app_key, name)
        elif kind == "plan":
            self.plan(order)
        elif kind == "plan_cancel":
            self.plans.cancel(str(order.get("id")))
        elif kind == "plan_forget":
            self.plans.forget(str(order.get("id")))
        elif kind == "diagnostic":
            self.diagnose()
        elif kind == "discover":
            self.discover()
        elif kind == "check_update":
            self.check_update()
        elif kind == "update":
            self.install_update()
        elif kind == "menu":
            self.console(str(HERE / "main.py"))
        elif app_key in engine.APPS and kind in ("open", "close", "restart", "login", "new"):
            getattr(self, f"do_{kind}")(app_key, name)
        elif app_key == AGY[0] and kind in ("open", "close", "restart"):
            threading.Thread(target={"open": self.open_antigravity, "close": self.close_antigravity,
                                     "restart": self.restart_antigravity}[kind], daemon=True).start()
        elif app_key == OC[0] and kind == "open":
            threading.Thread(target=self.open_opencode, daemon=True).start()
        elif app_key in DISPLAY and kind == "rename":
            self.rename((app_key, name), str(order.get("label") or ""))
        elif app_key in DISPLAY and kind == "identity":
            self.set_identity((app_key, name), order)

    # --- Messages planifiés --- #
    @staticmethod
    def config_home(app_key: str, name: str | None) -> Path | None:
        """Dossier d'état de la ligne de commande de ce compte, s'il en a un propre ; None = celui de l'utilisateur."""
        sub = ".claude" if app_key == "claude" else ".codex"
        if name is not None:
            folder = DATA_HOME / engine.APPS[app_key].profiles_dirname / name / sub
            return folder if folder.is_dir() else None
        return None

    def cli_home(self, app_key: str, name: str | None) -> Path:
        return self.config_home(app_key, name) or Path.home() / (".claude" if app_key == "claude" else ".codex")

    def cli_env(self, app_key: str, name: str | None) -> dict:
        env = dict(os.environ)
        own = self.config_home(app_key, name)
        env["CLAUDE_CONFIG_DIR" if app_key == "claude" else "CODEX_HOME"] = str(own or self.cli_home(app_key, name))
        return env

    def known_sessions(self, app_key: str, name: str | None, limit: int = 25) -> list[dict]:
        home = self.cli_home(app_key, name)
        return scheduler.claude_sessions(home, limit) if app_key == "claude" else scheduler.codex_sessions(home, limit)

    def list_sessions(self, app_key: str | None, name: str | None) -> None:
        if app_key not in scheduler.CLI:
            return

        def work() -> None:
            self.messages.put(("sessions", app_key, name, self.known_sessions(app_key, name)))

        threading.Thread(target=work, daemon=True).start()

    def next_reset(self, key: Key) -> float | None:
        result = self.result(key)
        if result is None or not result.ok:
            return None
        rows = [row for row in result.rows if row[0][:-1].isdigit()]
        rows.sort(key=lambda row: row[0] != "5h")
        seconds = usage._reset_seconds(rows[0][2]) if rows else None
        return None if seconds is None else time.time() + max(0, seconds) + 30  # un peu après, le temps que le quota soit servi

    def plan(self, order: dict) -> None:
        key = (order.get("app"), order.get("name") or None)
        if order.get("when") == "reset":
            at = self.next_reset(key) if key[0] in scheduler.CLI else None
            if at is None:
                self.say("Heure du prochain reset inconnue : choisis une heure précise.", "error")
                return
            order = {**order, "at": at}
        task_id, error = self.plans.add(order)
        if error:
            self.say(error, "error")
        else:
            self.say("Message planifié à " + time.strftime("%H:%M le %d/%m", time.localtime(order["at"])), "ok")

    def plan_check(self, task: dict) -> str:
        if not re.fullmatch(r"[A-Za-z0-9_.-]{1,80}", task["session"]):
            return "Identifiant de conversation invalide."
        key = (task["app"], task["name"])
        if task["app"] == "claude":
            if not any(self.cli_home("claude", task["name"]).glob(f"projects/*/{task['session']}.jsonl")):
                return "Conversation introuvable pour ce compte."
        elif task["session"] not in {s["id"] for s in self.known_sessions(*key, limit=500)}:
            return "Conversation introuvable pour ce compte."
        if shutil.which(scheduler.CLI[task["app"]]) is None:
            return f"La commande « {scheduler.CLI[task['app']]} » est introuvable sur ce PC."
        return ""

    def plan_busy(self, task: dict) -> bool:
        return self.working((task["app"], task["name"]))["busy"] > 0

    def send_planned(self, task: dict) -> tuple[str, str]:
        exe = shutil.which(scheduler.CLI[task["app"]])
        return scheduler.real_runner(task, self.cli_env(task["app"], task["name"]), exe)

    def plan_done(self, task: dict) -> None:
        label = self.label((task["app"], task["name"]))
        what = {"done": "message planifié envoyé", "failed": "message planifié non envoyé",
                "missed": "message planifié manqué", "unknown": "message planifié : résultat inconnu"}.get(task["status"])
        if what:
            detail = "" if task["status"] == "done" else f" ({task['detail']})"
            self.alerts.push("done", (task["app"], task["name"]), f"{label} : {what}{detail}", time.time())

    def plan_tick(self) -> None:
        task = self.plans.tick()
        if task is not None:
            self.sending.submit(self.plans.execute, task)

    # --- Assistant de premier lancement --- #
    def discover(self) -> None:
        """Cherche les applications installées (PowerShell, quelques secondes) sans bloquer la boucle."""
        if self.discovering:
            return
        self.discovering = True

        def work() -> None:
            try:
                profiles = {app.key: sorted((p.name for p in engine.list_profiles(DATA_HOME / app.profiles_dirname)),
                                            key=str.casefold) for app in engine.APPS.values()}
                profiles["codex"] = [name for name in profiles["codex"] if name != self.codex_main]
                found = discovery.detect(lambda key: engine.find_app_exe(refresh=True, app=engine.APPS[key]), profiles,
                                         self.agy.exe if self.agy.installed else None,
                                         discovery.find_opencode(discovery.home_dir()),
                                         lambda app, name: self.label((app, name)) if app in engine.APPS else "Compte principal")
            except Exception:  # la recherche ne doit jamais faire tomber le moteur
                found = []
            self.messages.put(("discovered", found))

        threading.Thread(target=work, daemon=True).start()

    # --- Diagnostic --- #
    def diagnose(self) -> None:
        """Rassemble le rapport (sans rien envoyer) : la recherche des applications peut prendre quelques secondes."""
        if self.diagnosing:
            return
        self.diagnosing = True
        rows, now = self.rows(), time.time()
        snapshot = [(key, self.result(key), key in self.running) for key in rows]
        names = [self.original(key) for key in rows] + [self.alias(key) for key in rows]

        def work() -> None:
            try:
                facts = self.diagnostic_facts(snapshot, now)
                report = diagnostic.build(facts, [n for n in names if n], str(Path.home()), now)
                self.messages.put(("diagnosed", {"summary": diagnostic.summary(report), "text": diagnostic.render(report)}))
            except Exception as error:  # le diagnostic ne doit jamais faire tomber le moteur
                text = diagnostic.redact(f"Diagnostic impossible : {error}", names, str(Path.home()))
                self.messages.put(("diagnosed", {"summary": [text], "text": text}))

        threading.Thread(target=work, daemon=True).start()

    def diagnostic_facts(self, snapshot: list, now: float) -> dict:
        apps, accounts, count = [], [], 0
        for app in engine.APPS.values():
            exe = engine.find_app_exe(app=app)
            mine = [item for item in snapshot if item[0][0] == app.key] if exe is not None else []
            apps.append({"nom": app.display, "installee": exe is not None, "version": engine.app_version(exe),
                         "ouverte": any(item[2] for item in mine), "comptes": len(mine)})
            for key, result, running in mine:
                count += 1
                error = "" if result is None or result.ok else (result.error or "quota illisible")
                kind, advice = diagnostic.cause(error, exe is not None)
                accounts.append({"nom": f"Compte {count}", "application": app.display, "ouvert": running,
                                 "dernier_releve": diagnostic.clock(result.checked_at) if result is not None and result.checked_at else "",
                                 "erreur": error, "cause": kind, "conseil": advice})
        if self.agy.installed:
            count += 1
            error = "" if self.agy.limits else self.agy.issue
            kind, advice = diagnostic.cause(error)
            apps.append({"nom": "Antigravity", "installee": True, "version": "", "ouverte": bool(self.agy.pids), "comptes": 1})
            accounts.append({"nom": f"Compte {count}", "application": "Antigravity", "ouvert": bool(self.agy.pids),
                             "dernier_releve": diagnostic.clock(self.agy.checked_at), "erreur": error, "cause": kind, "conseil": advice})
        age = None if self.last_fetch is None else int(time.monotonic() - self.last_fetch)
        return {"multi_claude": engine.MANAGER_VERSION, **diagnostic.system_facts(), "applications": apps, "comptes": accounts,
                "moteur": {"etat": "actif" + (", lecture en cours" if self.fetching else ""),
                           "dernier_cycle_il_y_a_s": age, "mise_a_jour": self.update["step"] or ("disponible" if self.update["version"] else "à jour")},
                "fichiers": diagnostic.size_of(engine.RUNTIME_DIR)}

    # --- Sauvegarde des réglages --- #
    def backup(self, what: str, path: str) -> None:
        data, registry = engine.RUNTIME_DIR, backup.WinRegistry()

        def work() -> None:
            try:
                if what == "export":
                    count = backup.export(data, registry, engine.MANAGER_VERSION, Path(path))
                    self.say(f"Réglages exportés : {count} valeurs. Aucune connexion n'y figure.", "ok")
                    return
                source = backup.latest(data) if what == "undo" else Path(path)
                if source is None:
                    raise backup.Refused("Aucune restauration à annuler.")
                todo, notes, text = backup.preview(data, registry, source)
                if not self.ask("", None, text, "Restaurer"):
                    self.say("Restauration annulée, rien n'a changé")
                    return
                backup.snapshot(data, registry, engine.MANAGER_VERSION)
                backup.apply(data, registry, todo, engine._write_atomic)
                self.labels = self.load_labels()
                self.identity = self.load_identity()
                self.alerts.load()
                self.close_hidden = self.load_options().get("close_hidden", True) is not False
                self.restored += 1
                self.say(f"Réglages restaurés : {len(todo)} changés" + (f", {len(notes)} ignorés" if notes else ""), "ok")
            except backup.Refused as error:
                self.say(str(error), "error")
            except (OSError, RuntimeError, ValueError) as error:
                self.say(f"Restauration impossible, tes réglages sont remis comme avant ({error.__class__.__name__}).", "error")
            finally:
                self.messages.put(("changed",))

        self.actions.submit(work)

    # --- Actions --- #
    def open_opencode(self) -> None:
        exe = self.opencode.exe
        if exe is None or not exe.is_file():
            self.say("OpenCode : programme introuvable, ouvre-le depuis son raccourci.", "error")
            return
        try:
            subprocess.Popen([str(exe)], creationflags=engine.DETACHED_FLAGS, close_fds=True,
                             stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        except OSError as error:
            self.say(f"OpenCode : {error}", "error")

    def open_antigravity(self) -> None:
        label = self.label(AGY)
        try:
            subprocess.Popen([str(self.agy.exe)], creationflags=engine.DETACHED_FLAGS, close_fds=True,
                             stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        except OSError as error:
            self.say(str(error), "error")
        else:
            self.say(f"{label} est ouvert", "ok")

    def close_antigravity(self, then=None) -> bool:
        """Demande la fermeture comme un clic sur la croix : Antigravity peut proposer d'enregistrer."""
        label = self.label(AGY)
        self.say(f"Fermeture de {label}…")
        for pid in list(self.agy.main):
            subprocess.run(["taskkill", "/PID", str(pid)], capture_output=True, creationflags=engine.NO_WINDOW)
        for _ in range(16):
            time.sleep(0.5)
            if not self.agy.pids:
                if then is None:
                    self.say(f"{label} est fermé", "ok")
                return True
        self.say(f"{label} est encore ouvert : regarde s'il pose une question.", "error")
        return False

    def restart_antigravity(self) -> None:
        """Ferme sa seule instance, attend qu'elle ait disparu, la rouvre. Une session au travail demande confirmation."""
        label = self.label(AGY)
        if not self.opened(AGY):
            self.say(f"{label} n'est pas ouvert.", "error")
            return
        if not self.confirm_busy(AGY, label):
            self.say("Annulé")
        elif self.close_antigravity(then="restart"):
            self.open_antigravity()

    def run_action(self, app_key: str, doing: str, work) -> None:
        self.say(doing)

        def job() -> None:
            try:
                engine.set_app(engine.APPS[app_key], persist=False)
                self.say(work(), "ok")
            except (OSError, RuntimeError, ValueError, subprocess.SubprocessError) as error:
                self.say(str(error), "error")
            finally:
                self.messages.put(("changed",))

        self.actions.submit(job)

    def ask(self, app_key: str, name: str, text: str, yes: str) -> bool:
        """Pose une question dans l'application et attend la réponse, depuis le fil des actions."""
        answered, answer = threading.Event(), []
        self.messages.put(("ask", {"app": app_key, "name": name, "text": text, "yes": yes},
                           lambda ok: (answer.append(ok), answered.set())))
        answered.wait()
        return answer[0]

    def launch(self, app_key: str, name: str | None, confirm=None) -> bool:
        """Ouvre un compte du moteur, dans l'application courante. Faux si l'utilisateur a annulé."""
        if name is None:
            engine.launch_main()
        elif not engine.launch_account(name, confirm_restart=confirm or (lambda _pids: self.ask(
                app_key, name, "La fenêtre Codex principale va redémarrer avec ce compte.", "Redémarrer"))):
            return False
        return True

    def do_open(self, app_key: str, name: str | None) -> None:
        label = self.label((app_key, name))
        self.run_action(app_key, f"Ouverture de {label}…",
                        lambda: f"{label} est ouvert" if self.launch(app_key, name) else "Annulé")

    def confirm_busy(self, key: Key, label: str) -> bool:
        """Redémarrer arrête les sessions : si l'une travaille ou attend une réponse, demander d'abord."""
        counts = self.working(key)
        if not counts["busy"] and not counts["waiting"]:
            return True
        return self.ask(key[0], key[1], f"{label} a une session au travail ou qui attend une réponse. "
                                        "Le redémarrer l'arrête.", "Redémarrer")

    def do_restart(self, app_key: str, name: str | None) -> None:
        """Ferme le compte, attend ses processus, le rouvre avec le même profil. Les autres comptes ne bougent pas."""
        key, label = (app_key, name), self.label((app_key, name))

        def work() -> str:
            if not self.opened(key):
                return f"{label} n'est pas ouvert."
            if not self.confirm_busy(key, label):
                return "Annulé"
            engine.restart_instance(engine.APPS[app_key], None if name is None else [name],
                                    lambda: self.launch(app_key, name, lambda _pids: True))
            self.next_scan = 0.0
            return f"{label} a redémarré"

        self.run_action(app_key, f"Redémarrage de {label}…", work)

    # --- Après une mise à jour de Claude ou Codex --- #
    def track_updates(self) -> None:
        """Retient les comptes ouverts ; un compte qui disparaît fait vérifier si l'application vient d'être mise à jour."""
        now = time.monotonic()
        for app in engine.APPS.values():
            self.updates.seen(app.key, {key[1] for key in self.running if key[0] == app.key}, now)
            if self.offer_relaunch and app.key not in self.checking_update and (
                    self.updates.pending(app.key) or app.key not in self.baseline):
                self.checking_update.add(app.key)
                threading.Thread(target=self.look_for_update, args=(app,), daemon=True).start()

    def look_for_update(self, app: engine.App) -> None:
        try:
            exe = engine.find_app_exe(refresh=True, app=app)
            self.baseline.add(app.key)
            names = self.updates.changed(app.key, str(exe) if exe else None, time.monotonic())
        except (OSError, RuntimeError, subprocess.SubprocessError):
            names = []
        finally:
            self.checking_update.discard(app.key)
        if names:
            self.offer(app, names)

    def offer(self, app: engine.App, names: list) -> None:
        """Propose de rouvrir les comptes qui étaient ouverts. Refuser, ou ne pas répondre, ne change rien."""
        labels = ", ".join(self.label((app.key, name)) for name in names)
        while self.question is not None:
            time.sleep(1)
        if not self.ask(app.key, "", f"{app.display} a été mis à jour et s'est fermé. Rouvrir {labels} ?", "Rouvrir"):
            return

        def work() -> str:
            reopened = []
            for name in names:
                if self.launch(app.key, name, lambda _pids: True):
                    reopened.append(self.label((app.key, name)))
            self.next_scan = 0.0
            return "Rouvert : " + ", ".join(reopened) if reopened else "Annulé"

        self.run_action(app.key, f"Réouverture de {labels}…", work)

    def do_close(self, app_key: str, name: str | None) -> None:
        label = self.label((app_key, name))
        self.run_action(app_key, f"Fermeture de {label}…", lambda: (
            f"{label} est fermé" if engine.close_instances(engine.APPS[app_key], None if name is None else [name])
            else f"{label} était déjà fermé"))

    def rename(self, key: Key, label: str) -> None:
        """Change le nom affiché, même compte ouvert. Un nom vide rend le nom d'origine."""
        label = " ".join(label.split())[:40]
        if label and any(self.label(other).casefold() == label.casefold()
                         for other in [*self.rows(), AGY] if other != key and other[0] == key[0]):
            self.say(f"{label} est déjà pris.", "error")
            return
        labels = dict(self.labels)
        labels.pop(f"{key[0]}|{key[1] or ''}", None)
        if label and label != self.original(key):
            labels[f"{key[0]}|{key[1] or ''}"] = label
        try:
            self.save_labels(labels, self.identity)
        except OSError as error:
            self.say(f"Nom non enregistré : {error}", "error")
            return
        self.labels = labels
        self.say(f"Compte renommé : {self.label(key)}", "ok")

    @staticmethod
    def save_labels(labels: dict, identity: dict) -> None:
        """Un seul fichier : les noms, et sous « identity » les descriptions, couleurs et glyphes."""
        LABELS.parent.mkdir(parents=True, exist_ok=True)
        document = {**labels, "identity": identity} if identity else labels
        engine._write_atomic(LABELS, json.dumps(document, ensure_ascii=False, indent=2).encode("utf-8"))

    def set_identity(self, key: Key, order: dict) -> None:
        """Description, couleur et glyphe d'un compte. Un champ vide l'efface ; le dossier du profil ne bouge pas."""
        note, glyph = backup.clean_note(order.get("note")), backup.clean_glyph(order.get("glyph"))
        color = order.get("color") or ""
        if color and color not in backup.PALETTE:
            self.say("Couleur inconnue : choisis-en une dans la palette.", "error")
            return
        if str(order.get("glyph") or "").strip() and not glyph:
            self.say(f"Un seul émoji ou une initiale, {backup.GLYPH_MAX} caractères au plus, sans espace.", "error")
            return
        entry = {name: value for name, value in (("note", note), ("color", color), ("glyph", glyph)) if value}
        identity = dict(self.identity)
        identity.pop(f"{key[0]}|{key[1] or ''}", None)
        if entry:
            identity[f"{key[0]}|{key[1] or ''}"] = entry
        try:
            self.save_labels(self.labels, identity)
        except OSError as error:
            self.say(f"Identité non enregistrée : {error}", "error")
            return
        self.identity = identity
        self.say(f"Identité de {self.label(key)} enregistrée", "ok")

    def do_login(self, app_key: str, name: str | None) -> None:
        if name is None:
            self.say("Connecte-toi directement dans l'application.")
            return
        self.say("Suis les étapes dans la console qui s'ouvre.")
        self.console(str(Path(__file__).resolve()), "--sign-in", app_key, name)

    def do_new(self, app_key: str, name: str | None) -> None:
        name = (name or "").strip()
        if not engine.valid_profile_name(name):
            self.say('Nom invalide. Évite < > : " / \\ | ? *', "error")
        elif (DATA_HOME / engine.APPS[app_key].profiles_dirname / name).exists():
            self.say(f"{name} existe déjà.", "error")
        else:
            def work() -> str:
                engine.create_profile(name)
                self.console(str(Path(__file__).resolve()), "--sign-in", app_key, name)
                return f"{name} est créé. Connecte-le dans la console."

            self.run_action(app_key, f"Création de {name}…", work)

    def console(self, *args: str) -> None:
        python = Path(sys.executable).with_name("python.exe")
        process = subprocess.Popen([str(python if python.exists() else sys.executable), *args], cwd=HERE,
                                   env={**os.environ, HOME_VAR: str(DATA_HOME)},
                                   creationflags=subprocess.CREATE_NEW_CONSOLE)

        def wait() -> None:
            process.wait()
            self.messages.put(("refresh",))  # un compte a pu être connecté ou remplacé

        threading.Thread(target=wait, daemon=True).start()

def sign_in(app_key: str, name: str) -> int:
    """Réutilise la connexion du gestionnaire, qui met de côté puis restaure la session principale."""
    manager._enable_ansi()
    sys.stdout.reconfigure(encoding="utf-8")
    engine.initialize_runtime()
    engine.set_app(engine.APPS[app_key], persist=False)
    if not manager._recover_interrupted():
        return 1
    state = manager.State()
    manager.sign_in_profile(name, state)
    if state.status:
        manager.pause(f"\n  {state.status}\n  [Entrée] ")
    return 0


def run() -> int:
    if len(sys.argv) == 4 and sys.argv[1] == "--sign-in" and sys.argv[2] in engine.APPS:
        return sign_in(sys.argv[2], sys.argv[3])
    engine.initialize_runtime()
    output = sys.stdout.buffer

    def emit(line: str) -> None:
        output.write(line.encode("utf-8") + b"\n")
        output.flush()

    backend = Backend(emit)

    def listen() -> None:
        for line in sys.stdin.buffer:
            try:
                backend.messages.put(("command", json.loads(line.decode("utf-8-sig"))))
            except ValueError:
                pass
        os._exit(0)  # l'application est fermée

    threading.Thread(target=listen, daemon=True).start()
    backend.run()
    return 0


if __name__ == "__main__":
    raise SystemExit(run())
