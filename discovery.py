"""Assistant de premier lancement : ce que Quotax trouve sur ce PC.

Ne lit que des chemins et des noms de dossiers : aucun contenu de profil, aucune connexion.
"""
from __future__ import annotations

import os
import shutil
from pathlib import Path
from typing import Callable

# Où chercher OpenCode, qui n'est pas un paquet Windows : le PATH, puis ses dossiers d'installation habituels.
OPENCODE_CANDIDATES = (
    (".opencode", "bin", "opencode.exe"),
    (".local", "bin", "opencode.exe"),
    ("AppData", "Roaming", "npm", "opencode.cmd"),
)

MISSING = {
    "claude": "Claude Desktop est introuvable. Installe-le depuis claude.ai/download, puis rouvre l'assistant.",
    "codex": "Codex n'est pas installé (Microsoft Store). Les comptes Codex n'apparaîtront qu'après son installation.",
    "antigravity": "Antigravity n'est pas installé. Ses quotas se lisent seulement quand il est ouvert.",
    "opencode": "OpenCode n'est pas installé : rien à suivre de ce côté.",
}


def find_opencode(home: Path, which: Callable[[str], str | None] = shutil.which) -> Path | None:
    found = which("opencode")
    if found:
        return Path(found)
    for parts in OPENCODE_CANDIDATES:
        candidate = home.joinpath(*parts)
        if candidate.is_file():
            return candidate
    return None


def entry(key: str, display: str, exe: Path | None, accounts: list[dict]) -> dict:
    installed = exe is not None
    return {"key": key, "display": display, "installed": installed,
            "accounts": accounts if installed else [], "hint": "" if installed else MISSING[key]}


def detect(find_exe: Callable[[str], Path | None], profiles: dict[str, list[str]], antigravity: Path | None,
           opencode: Path | None, labels: Callable[[str, str | None], str] | None = None) -> list[dict]:
    """Une ligne par application : installée ou non, et ses comptes déjà présents.

    find_exe(app_key) cherche Claude ou Codex ; profiles donne les noms de profils par application ;
    le compte principal (name None) existe dès que l'application est installée.
    """
    label = labels or (lambda app, name: name or "Compte principal")
    found = []
    for key, display in (("claude", "Claude"), ("codex", "Codex")):
        try:
            exe = find_exe(key)
        except (OSError, RuntimeError):
            exe = None
        accounts = [{"name": None, "label": label(key, None)}]
        accounts += [{"name": name, "label": label(key, name)} for name in profiles.get(key, [])]
        found.append(entry(key, display, exe, accounts))
    found.append(entry("antigravity", "Antigravity", antigravity, [{"name": None, "label": label("antigravity", None)}]))
    found.append(entry("opencode", "OpenCode", opencode, [{"name": None, "label": label("opencode", None)}]))
    return found


def home_dir() -> Path:
    return Path(os.environ.get("USERPROFILE") or Path.home())
