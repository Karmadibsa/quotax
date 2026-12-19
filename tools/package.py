"""Construit dist/Multi-Claude-vX.Y.Z.zip : l'exe, les fichiers dont il a besoin et un Python.

    python tools/package.py 3.5.0                 avec le Python « embeddable » officiel dans python/
    python tools/package.py 3.5.0 --sans-python   sans lui : Python 3.9+ doit être installé sur le PC
"""
from __future__ import annotations

import argparse
import hashlib
import subprocess
import urllib.request
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parent.parent
FILES = [
    "Quotax.exe", "MultiClaude.exe", "backend.py", "activity.py", "opencode.py", "preflight.py", "alerts.py", "diagnostic.py", "discovery.py", "history.py", "backup.py", "scheduler.py", "relaunch.py", "engine.py", "usage.py", "main.py", "afk.py", "launcher.pyw",
    "LICENSE", "README.md", "CHANGELOG.md",
    "docs/ilot.png", "docs/repos.png", "docs/styles.png", "docs/verre.png", "docs/menus.png",
]

# Dernière 3.12 publiée avec des binaires Windows. Empreinte : fichier .spdx.json à côté de l'archive.
PYTHON_VERSION = "3.12.10"
PYTHON_ARCHIVE = f"python-{PYTHON_VERSION}-embed-amd64.zip"
PYTHON_URL = f"https://www.python.org/ftp/python/{PYTHON_VERSION}/{PYTHON_ARCHIVE}"
PYTHON_SHA256 = "4acbed6dd1c744b0376e3b1cf57ce906f9dc9e95e68824584c8099a63025a3c3"

# Ce fichier remplace tout le calcul de sys.path, dossier du script compris : « .. » est le
# dossier de l'application, où se trouvent backend.py et ses voisins.
PTH_NAME = "python312._pth"
PTH = "python312.zip\n.\n..\n"


def _verified(path: Path) -> Path:
    digest = hashlib.sha256(path.read_bytes()).hexdigest()
    if digest != PYTHON_SHA256:
        raise SystemExit(f"Empreinte SHA-256 inattendue pour {path} : {digest}. Supprime ce fichier et recommence.")
    return path


def fetch_python(cache: Path = ROOT / "build") -> Path:
    """L'archive officielle, téléchargée une fois puis revérifiée à chaque emploi."""
    path = cache / PYTHON_ARCHIVE
    if not path.exists():
        cache.mkdir(parents=True, exist_ok=True)
        partial = path.with_name(path.name + ".part")
        with urllib.request.urlopen(PYTHON_URL, timeout=60) as response:
            partial.write_bytes(response.read())
        _verified(partial).replace(path)
    return _verified(path)


def write_zip(target: Path, python: Path | None, root: Path = ROOT) -> None:
    target.parent.mkdir(parents=True, exist_ok=True)
    with ZipFile(target, "w", ZIP_DEFLATED) as archive:
        for name in FILES:
            # L'ancien nom de l'exe : une copie qui passe la main à Quotax.exe, pour les raccourcis existants.
            source = root / ("Quotax.exe" if name == "MultiClaude.exe" else name)
            archive.write(source, f"Multi-Claude/{name}")
        if python is None:
            return
        with ZipFile(python) as embedded:
            if PTH_NAME not in embedded.namelist():
                raise SystemExit(f"{PTH_NAME} absent de {python.name}.")
            for name in embedded.namelist():
                data = PTH.encode("ascii") if name == PTH_NAME else embedded.read(name)
                archive.writestr(f"Multi-Claude/python/{name}", data, compress_type=ZIP_DEFLATED)


def main() -> None:
    parser = argparse.ArgumentParser(description="Construit le ZIP de Quotax.")
    parser.add_argument("version", help="par exemple 3.5.0")
    parser.add_argument("--sans-python", action="store_true", help="ne pas inclure Python")
    options = parser.parse_args()
    if f'MANAGER_VERSION = "{options.version}"' not in (ROOT / "engine.py").read_text("utf-8"):
        raise SystemExit(f"MANAGER_VERSION dans engine.py n'est pas {options.version}.")  # la mise à jour refuserait ce ZIP
    python = None if options.sans_python else fetch_python()
    subprocess.run(["cmd", "/c", str(ROOT / "build.bat")], check=True, stdin=subprocess.DEVNULL)
    suffix = "-sans-python" if options.sans_python else ""
    target = ROOT / "dist" / f"Multi-Claude-v{options.version}{suffix}.zip"
    write_zip(target, python)
    print(f"{target} ({target.stat().st_size / 1_000_000:.1f} Mo)")


if __name__ == "__main__":
    main()
