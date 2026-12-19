"""OpenCode : ses sessions, lues en lecture seule dans sa base SQLite (~/.local/share/opencode/opencode.db).

OpenCode n'a pas de quota propre : rien n'est inventé. Seuls les états (au travail ou non), le nom du dossier
du projet et le nombre de jetons sont lus, jamais le contenu des conversations.
La base ne reçoit jamais d'écriture : ouverte avec mode=ro et PRAGMA query_only.
"""
from __future__ import annotations

import os
import sqlite3
import time
from pathlib import Path

PROGRAMS = ("opencode-desktop.exe", "opencode-cli.exe", "opencode.exe")
STALE = 10 * 60      # une session « occupée » muette depuis ce temps est celle d'un OpenCode arrêté net
RECENT = 2 * 3600    # une session ouverte récemment, sans travail en cours, est « inactive »


def database() -> Path:
    base = os.environ.get("XDG_DATA_HOME")
    return (Path(base) if base else Path.home() / ".local" / "share") / "opencode" / "opencode.db"


def _seconds(value) -> float:
    """OpenCode date en millisecondes ; accepte aussi des secondes."""
    try:
        number = float(value)
    except (TypeError, ValueError):
        return 0.0
    return number / 1000 if number > 1e11 else number


def midnight(now: float) -> float:
    local = time.localtime(now)
    return time.mktime((local.tm_year, local.tm_mon, local.tm_mday, 0, 0, 0, 0, 0, -1))


def read(path: Path, now: float) -> dict | None:
    """{'busy', 'idle', 'projects', 'tokens'} ou None si la base est absente, verrouillée ou d'un autre schéma."""
    if not path.is_file():
        return None
    try:
        db = sqlite3.connect(path.as_uri() + "?mode=ro", uri=True, timeout=2)
    except sqlite3.Error:
        return None
    try:
        db.execute("PRAGMA query_only = 1")
        rows = db.execute(
            "SELECT directory, parent_id, time_created, time_updated, time_busy, time_idle, "
            "tokens_input, tokens_output, tokens_reasoning FROM session_v2 "
            "WHERE time_archived IS NULL AND time_suspended IS NULL").fetchall()
    except sqlite3.Error:
        return None  # version d'OpenCode au schéma différent : l'activité reste inconnue
    finally:
        db.close()
    busy = idle = tokens = 0
    projects: list[str] = []
    today = midnight(now)
    for directory, parent, created, updated, t_busy, t_idle, t_in, t_out, t_reason in rows:
        updated_s = _seconds(updated)
        if _seconds(created) >= today:
            tokens += sum(n for n in (t_in, t_out, t_reason) if isinstance(n, int))
        working = bool(t_busy) and _seconds(t_busy) > _seconds(t_idle) and now - updated_s < STALE
        if working:
            busy += 1 if parent is None else 0  # un sous-agent travaille pour sa session : une seule à compter
            name = Path(str(directory or "")).name
            if name and name not in projects and parent is None:
                projects.append(name)
        elif parent is None and now - updated_s < RECENT:
            idle += 1
    return {"busy": busy, "idle": idle, "projects": projects, "tokens": tokens}


class OpenCode:
    def __init__(self, path: Path | None = None) -> None:
        self.path = path or database()
        self.pids: list[int] = []
        self.exe: Path | None = None
        self.info: dict | None = None

    @property
    def installed(self) -> bool:
        return self.path.is_file() or self.exe is not None

    def watch(self, running: dict[int, tuple[int, str]], image_path) -> None:
        self.pids = [pid for pid, (_, name) in running.items() if name in PROGRAMS]
        if self.pids and self.exe is None:
            ordered = sorted(self.pids, key=lambda pid: PROGRAMS.index(running[pid][1]))
            self.exe = next((p for p in map(image_path, ordered) if p is not None), None)

    def refresh(self, now: float | None = None) -> dict | None:
        self.info = read(self.path, time.time() if now is None else now) if self.pids else None
        return self.info
