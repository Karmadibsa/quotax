"""Ce que font les applications en ce moment, lu sur le disque et dans la liste des processus.

- Claude Code écrit l'état de chaque session dans ~/.claude/sessions/<pid>.json (busy / idle).
- Codex note le début et la fin de chaque tâche dans son journal de session.
- Antigravity donne ses quotas par son serveur local (127.0.0.1), avec le jeton qu'il dépose
  dans ~/.gemini/antigravity/daemon. Le jeton n'est ni gardé ni envoyé ailleurs.

Seuls les états et les types d'événements sont lus, jamais le contenu des conversations.
"""
from __future__ import annotations

import ctypes
import json
import os
import time
import urllib.error
import urllib.request
from ctypes import wintypes
from http.client import HTTPException
from pathlib import Path

_kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)


class _Entry(ctypes.Structure):
    _fields_ = [("dwSize", wintypes.DWORD), ("cntUsage", wintypes.DWORD), ("pid", wintypes.DWORD),
                ("heap", ctypes.c_size_t), ("module", wintypes.DWORD), ("threads", wintypes.DWORD),
                ("parent", wintypes.DWORD), ("priority", wintypes.LONG), ("flags", wintypes.DWORD),
                ("name", wintypes.WCHAR * 260)]


_kernel32.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
_kernel32.CreateToolhelp32Snapshot.argtypes = [wintypes.DWORD, wintypes.DWORD]
_kernel32.Process32FirstW.argtypes = _kernel32.Process32NextW.argtypes = [wintypes.HANDLE, ctypes.POINTER(_Entry)]
_kernel32.OpenProcess.restype = wintypes.HANDLE
_kernel32.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
_kernel32.QueryFullProcessImageNameW.argtypes = [wintypes.HANDLE, wintypes.DWORD, wintypes.LPWSTR,
                                                 ctypes.POINTER(wintypes.DWORD)]
_kernel32.CloseHandle.argtypes = [wintypes.HANDLE]
_ntdll = ctypes.WinDLL("ntdll")
_ntdll.NtQueryInformationProcess.restype = ctypes.c_ulong
_ntdll.NtQueryInformationProcess.argtypes = [wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p, wintypes.ULONG,
                                             ctypes.POINTER(wintypes.ULONG)]


class _Text(ctypes.Structure):
    _fields_ = [("size", wintypes.USHORT), ("room", wintypes.USHORT), ("at", ctypes.c_void_p)]


def processes() -> dict[int, tuple[int, str]]:
    """{pid: (pid du parent, nom du programme en minuscules)}"""
    found: dict[int, tuple[int, str]] = {}
    snapshot = _kernel32.CreateToolhelp32Snapshot(0x2, 0)
    if not snapshot or snapshot == wintypes.HANDLE(-1).value:
        return found
    try:
        entry = _Entry(dwSize=ctypes.sizeof(_Entry))
        more = _kernel32.Process32FirstW(snapshot, ctypes.byref(entry))
        while more:
            found[entry.pid] = (entry.parent, entry.name.lower())
            more = _kernel32.Process32NextW(snapshot, ctypes.byref(entry))
    finally:
        _kernel32.CloseHandle(snapshot)
    return found


def image_path(pid: int) -> Path | None:
    handle = _kernel32.OpenProcess(0x1000, False, pid)
    if not handle:
        return None
    try:
        size = wintypes.DWORD(1024)
        buffer = ctypes.create_unicode_buffer(size.value)
        ok = _kernel32.QueryFullProcessImageNameW(handle, 0, buffer, ctypes.byref(size))
        return Path(buffer.value) if ok else None
    finally:
        _kernel32.CloseHandle(handle)


def command_line(pid: int) -> str | None:
    """La ligne de commande d'un processus, ou None s'il est fermé ou protégé."""
    handle = _kernel32.OpenProcess(0x1000, False, pid)
    if not handle:
        return None
    try:
        size = wintypes.ULONG(0)
        _ntdll.NtQueryInformationProcess(handle, 60, None, 0, ctypes.byref(size))  # demande seulement la taille
        if size.value < ctypes.sizeof(_Text):
            raise OSError("Windows ne donne pas la ligne de commande")  # avant Windows 8.1
        buffer = ctypes.create_string_buffer(size.value)
        if _ntdll.NtQueryInformationProcess(handle, 60, buffer, size, ctypes.byref(size)):
            return None
        text = _Text.from_buffer(buffer)
        return ctypes.wstring_at(text.at, text.size // 2) if text.size else ""
    finally:
        _kernel32.CloseHandle(handle)


def details(names: set[str]) -> list[tuple[int, str, str, str]]:
    """(pid, nom en minuscules, programme, ligne de commande) des programmes demandés, sans lancer PowerShell."""
    found = []
    for pid, (_, name) in processes().items():
        if name in names:
            path, command = image_path(pid), command_line(pid)
            if path is not None and command is not None:
                found.append((pid, name, str(path), command))
    return found


_user32 = ctypes.WinDLL("user32")
_WindowProc = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
_user32.EnumWindows.argtypes = [_WindowProc, wintypes.LPARAM]
_user32.IsWindowVisible.argtypes = [wintypes.HWND]
_user32.GetWindowTextLengthW.argtypes = [wintypes.HWND]
_user32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]


def windowed() -> set[int]:
    """Les processus qui montrent au moins une fenêtre : visible, avec un titre. Une fenêtre réduite dans
    la barre des tâches compte, une application cachée dans la zone de notification non. Lecture seule."""
    found: set[int] = set()

    def look(window, _):
        if _user32.IsWindowVisible(window) and _user32.GetWindowTextLengthW(window) > 0:
            pid = wintypes.DWORD()
            _user32.GetWindowThreadProcessId(window, ctypes.byref(pid))
            found.add(pid.value)
        return True

    _user32.EnumWindows(_WindowProc(look), 0)
    return found


def _inside(path: Path, folder: Path) -> bool:
    return str(path).casefold().startswith(str(folder).casefold() + os.sep)


# --- Claude ----------------------------------------------------------------- #
def claude_sessions(profiles: Path, running: dict[int, tuple[int, str]],
                    terminal: dict[str, int] | None = None) -> dict[str | None, dict[str, int]]:
    """Par compte (None = principal) : nombre de sessions busy, waiting, idle.
    Les sessions lancées hors d'une fenêtre Claude (terminal, extension d'éditeur) ne sont dans aucun compte :
    si `terminal` est donné, elles y sont comptées à part, donc jamais deux fois."""
    counts: dict[str | None, dict[str, int]] = {}
    try:
        files = list((Path.home() / ".claude" / "sessions").glob("*.json"))
    except OSError:
        return counts
    for file in files:
        # Un fichier peut survivre à sa session : le processus doit encore exister.
        if not file.stem.isdigit() or running.get(int(file.stem), (0, ""))[1] != "claude.exe":
            continue
        try:
            session = json.loads(file.read_text("utf-8"))
        except (OSError, ValueError):
            continue  # en cours d'écriture : relu au prochain passage
        status = session.get("status") if isinstance(session, dict) else None
        path = image_path(int(file.stem))
        if path is None or status not in ("busy", "idle", "waiting"):
            continue
        if _inside(path, profiles):
            account = path.relative_to(profiles).parts[0] if path.is_relative_to(profiles) else None
        elif "claude-data" in str(path).casefold():
            account = None
        else:
            if terminal is not None:
                terminal[status] = terminal.get(status, 0) + 1
            continue  # Claude Code lancé dans un terminal : il n'appartient à aucune fenêtre
        counts.setdefault(account, {"busy": 0, "waiting": 0, "idle": 0})[status] += 1
    return counts


def codex_terminal(running: dict[int, tuple[int, str]]) -> int:
    """Combien de Codex CLI tournent dans un terminal (codex.exe, distinct de l'application ChatGPT).
    Le lanceur et son programme enfant portent le même nom : seul celui sans parent codex.exe compte.
    L'application Codex lance aussi des codex.exe à elle (parent ChatGPT.exe) : ce ne sont pas des terminaux.
    L'état et le compte de ces sessions ne sont pas lisibles de façon fiable : ils restent inconnus."""
    return sum(1 for _, (parent, name) in running.items()
               if name == "codex.exe" and running.get(parent, (0, ""))[1].lower() not in _CODEX_PARENTS)


_CODEX_PARENTS = {"codex.exe", "chatgpt.exe"}  # un codex.exe lancé par l'un d'eux n'est pas une session de terminal


# --- Codex ------------------------------------------------------------------ #
class CodexTasks:
    """Suit les journaux récents d'un dossier .codex : une tâche commencée et non finie est en cours."""

    RECENT = 15 * 60  # au-delà, un journal muet est celui d'une tâche interrompue
    TAIL = 4 * 1024 * 1024

    def __init__(self, home: Path) -> None:
        self.folder = home / "sessions"
        self.files: dict[Path, tuple[int, bool]] = {}  # position lue, tâche en cours
        self.next_listing = 0.0

    def busy(self) -> int:
        now = time.time()
        if now >= self.next_listing:
            self.next_listing = now + 10
            recent = {}
            for path in self.folder.rglob("rollout-*.jsonl"):
                try:
                    if now - path.stat().st_mtime < self.RECENT:
                        recent[path] = self.files.get(path, (-1, False))
                except OSError:
                    pass
            self.files = recent
        for path, (position, working) in list(self.files.items()):
            try:
                self.files[path] = self._read(path, position, working)
            except OSError:
                pass
        return sum(working for _, working in self.files.values())

    def _read(self, path: Path, position: int, working: bool) -> tuple[int, bool]:
        size = path.stat().st_size
        if position < 0 or size < position:
            position = max(0, size - self.TAIL)
        if size == position:
            return position, working
        with path.open("rb") as file:
            file.seek(position)
            data = file.read(size - position)
        end = data.rfind(b"\n") + 1  # la dernière ligne est peut-être incomplète
        for line in data[:end].splitlines():
            if b'"event_msg"' not in line[:200]:
                continue
            if b'"task_started"' in line[:300]:
                working = True
            elif b'"task_complete"' in line[:300] or b'"turn_aborted"' in line[:300]:
                working = False
        return position + end, working


# --- Antigravity ------------------------------------------------------------ #
class Antigravity:
    def __init__(self, local_appdata: str, cache: Path) -> None:
        self.folder = Path(local_appdata) / "Programs" / "antigravity"
        self.exe = self.folder / "Antigravity.exe"
        self.cache = cache
        self.pids: list[int] = []
        self.main: list[int] = []
        self.limits: list[dict] = []  # group, label, left, resets (secondes depuis 1970, ou 0)
        self.checked_at = 0.0
        self.issue = ""
        self.next_read = 0.0
        self.every = 300  # secondes entre deux lectures des quotas
        self.conversations = Path.home() / ".gemini" / "antigravity" / "conversations"
        try:
            saved = json.loads(cache.read_text("utf-8"))
            if all("group" in limit for limit in saved["limits"]):
                self.limits, self.checked_at = list(saved["limits"]), float(saved["checked_at"])
        except (OSError, ValueError, KeyError, TypeError):
            pass

    @property
    def installed(self) -> bool:
        return self.exe.is_file()

    def watch(self, running: dict[int, tuple[int, str]]) -> None:
        mine = {pid for pid, (_, name) in running.items() if name in ("antigravity.exe", "language_server.exe")}
        before = bool(self.pids)
        self.pids = [pid for pid in mine if running[pid][1] == "antigravity.exe"]
        self.main = [pid for pid in self.pids if running[pid][0] not in mine]
        if self.pids and not before:
            self.next_read = min(self.next_read, time.time() + 5)  # laisser le serveur démarrer

    WRITING = 15  # une conversation écrite depuis moins longtemps : l'agent répond en ce moment

    def busy(self, now: float | None = None) -> int:
        """Combien de conversations l'agent écrit en ce moment. Seule la date des fichiers est lue, jamais leur contenu."""
        if not self.pids:
            return 0
        now = time.time() if now is None else now
        try:
            with os.scandir(self.conversations) as entries:
                return sum(1 for entry in entries
                           if entry.is_file() and now - entry.stat().st_mtime < self.WRITING)
        except OSError:
            return 0

    def due(self) -> bool:
        now = time.time()
        renewed = any(0 < limit["resets"] <= now for limit in self.limits) and now - self.checked_at > 60
        return bool(self.pids) and (now >= self.next_read or renewed)

    def read(self, running: dict[int, tuple[int, str]]) -> None:
        self.next_read = time.time() + self.every
        server = self._server(running)
        if server is None:
            self.issue, self.next_read = "serveur Antigravity introuvable", time.time() + 30
            return
        port, token = server
        request = urllib.request.Request(
            f"http://127.0.0.1:{port}/exa.language_server_pb.LanguageServerService/RetrieveUserQuotaSummary", data=b"{}",
            headers={"Content-Type": "application/json", "Connect-Protocol-Version": "1", "X-Codeium-Csrf-Token": token})
        # Sans proxy : le jeton ne doit pas quitter ce PC.
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
        try:
            with opener.open(request, timeout=15) as response:
                self.limits = self.group(json.loads(response.read()))
        except (urllib.error.URLError, HTTPException, OSError, ValueError, KeyError, TypeError, AttributeError):
            self.issue, self.next_read = "quota illisible", time.time() + 60
            return
        self.issue, self.checked_at = "", time.time()
        try:
            self.cache.parent.mkdir(parents=True, exist_ok=True)
            self.cache.write_text(json.dumps({"limits": self.limits, "checked_at": self.checked_at}), "utf-8")
        except OSError:
            pass

    def _server(self, running: dict[int, tuple[int, str]]) -> tuple[int, str] | None:
        """Le fichier du serveur en cours. D'anciens fichiers restent : vérifier que c'est bien lui qui tourne."""
        folder = Path.home() / ".gemini" / "antigravity" / "daemon"
        for file in sorted(folder.glob("hub_*.json"), key=lambda p: p.stat().st_mtime, reverse=True):
            try:
                info = json.loads(file.read_text("utf-8"))
                pid, port, token = int(info["pid"]), int(info["httpPort"]), str(info["csrfToken"])
            except (OSError, ValueError, KeyError, TypeError):
                continue
            path = image_path(pid) if running.get(pid, (0, ""))[1] == "language_server.exe" else None
            if path is not None and _inside(path, self.folder):
                return port, token
        return None

    @staticmethod
    def group(answer: dict) -> list[dict]:
        """Gemini d'un côté, Claude de l'autre : chaque famille a sa limite de 5 h et sa limite hebdomadaire."""
        limits = []
        for family in answer["response"]["groups"]:
            for bucket in sorted(family["buckets"], key=lambda bucket: bucket.get("window") == "weekly"):
                if bucket.get("disabled"):
                    continue
                # Le serveur omet les valeurs nulles : pas de part restante veut dire 0.
                left = round(max(0.0, min(1.0, float(bucket.get("remainingFraction", 0)))) * 100)
                window = bucket.get("window", "")
                limits.append({"group": family["displayName"].split()[0], "label": "7j" if window == "weekly" else window,
                               "left": left, "resets": _timestamp(bucket.get("resetTime", ""))})
        return limits

    def current(self) -> list[dict]:
        """Sans les quotas déjà remis à zéro depuis le dernier relevé : leur valeur n'est plus connue."""
        now = time.time()
        return [limit for limit in self.limits if not 0 < limit["resets"] <= now]


def _timestamp(text: str) -> float:
    from datetime import datetime
    try:
        return datetime.fromisoformat(text.replace("Z", "+00:00")).timestamp()
    except ValueError:
        return 0.0
