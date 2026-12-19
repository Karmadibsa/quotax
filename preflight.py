"""Contrôles bon marché avant d'ouvrir un compte : chacun échoue avec une phrase précise."""
from __future__ import annotations

import shutil
import tempfile
from pathlib import Path

MIN_FREE_BYTES = 500 * 1024 * 1024  # un profil Electron neuf pèse plusieurs centaines de Mo


def megabytes(size: int) -> str:
    return f"{size // (1024 * 1024)} Mo"


def check_exe(display: str, exe: Path | None) -> Path:
    if exe is None:
        raise RuntimeError(f"{display} est introuvable : l'application n'est pas installée, a été déplacée ou désinstallée.")
    return exe


def check_profile(name: str, folder: Path) -> None:
    """Le dossier du profil existe, est un dossier et accepte l'écriture."""
    if not folder.is_dir():
        raise RuntimeError(f"Le dossier du compte {name} est introuvable ({folder}).")
    try:
        with tempfile.TemporaryFile(dir=folder):
            pass
    except OSError as error:
        raise RuntimeError(f"Le dossier du compte {name} n'est pas modifiable ({error.strerror or error}). "
                           "Vérifie ses droits ou ferme ce qui l'utilise.") from error


def check_unlocked(name: str, folder: Path) -> None:
    """Chromium/Electron garde `lockfile` ouvert tant que le profil sert : l'ouvrir en écriture échoue alors."""
    lock = folder / "lockfile"
    if not lock.exists():
        return
    try:
        with open(lock, "ab"):
            pass
    except PermissionError as error:
        raise RuntimeError(f"Le compte {name} est déjà utilisé par une autre fenêtre ou un autre processus. "
                           "Ferme-le d'abord : l'ouvrir deux fois abîmerait son profil.") from error
    except OSError:
        return  # illisible pour une autre raison : ne pas bloquer à tort


def check_disk(folder: Path, need: int = MIN_FREE_BYTES) -> None:
    probe = folder
    while not probe.exists() and probe.parent != probe:
        probe = probe.parent
    try:
        free = shutil.disk_usage(probe).free
    except OSError:
        return  # impossible à mesurer : ne pas bloquer pour autant
    if free < need:
        raise RuntimeError(f"Espace disque insuffisant : {megabytes(free)} libres, il en faut au moins {megabytes(need)}.")


def check_launch(display: str, name: str, exe: Path | None, folder: Path) -> Path:
    """Dans l'ordre le moins coûteux ; rien n'est créé tant qu'un contrôle échoue."""
    exe = check_exe(display, exe)
    check_disk(folder)
    folder.mkdir(parents=True, exist_ok=True)
    check_profile(name, folder)
    check_unlocked(name, folder)
    return exe

