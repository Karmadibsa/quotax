"""Profile and process management for Claude/Codex Multi-Instance.

State lives next to this file:
  <App.profiles_dirname>/<name>/  -> --user-data-dir for each profile
  data/state.json                  -> selected app, Codex launch mode, launch counter
"""
from __future__ import annotations

import base64
import errno
import hashlib
import json
import msvcrt
import os
import re
import shutil
import stat
import subprocess
import sys
import tempfile
import time
import urllib.request
import zipfile
import zlib
from collections.abc import Callable, Iterable, Iterator
from contextlib import contextmanager
from dataclasses import dataclass
from http.client import HTTPException
from pathlib import Path

import preflight


@dataclass(frozen=True)
class App:
    key: str
    display: str
    package_filter: str    # Get-AppxPackage -Name pattern
    publisher_hash: str    # WindowsApps fallback suffix
    package_prefix: str    # WindowsApps folder prefix, e.g. "Claude_" or "OpenAI.Codex_"
    exe_name: str          # filename inside <pkg>/app/
    profiles_dirname: str
    # Optional per-profile env overrides. Used when the app stores state
    # outside the Chromium --user-data-dir (e.g. Codex's ~/.codex/auth.json)
    # or when it explicitly ignores --user-data-dir and reads a custom env
    # var (e.g. CODEX_ELECTRON_USER_DATA_PATH, which Codex consults BEFORE
    # its singleton check so different values yield separate instances).
    # Format: tuple of (env_var_name, relative_subpath_under_profile_dir).
    env_overrides: tuple[tuple[str, str], ...] = ()
    # Logical userData folder name of the app's DEFAULT instance (no
    # --user-data-dir). That default slot is the only place the app's
    # protocol sign-in callback (claude://…) can ever land — see the
    # "Default-slot sign-in" section for where it REALLY lives on disk.
    # Empty = snapshot sign-in unsupported.
    userdata_dirname: str = ""


CLAUDE = App(
    key="claude", display="Claude",
    package_filter="*Claude*", publisher_hash="pzs8sxrjxfjjc",
    package_prefix="Claude_", exe_name="claude.exe",
    profiles_dirname="ClaudeProfiles",
    # Claude 2.x+ can redirect userData before its singleton check. Keep its
    # relocation target separate as well as passing --user-data-dir.
    env_overrides=(("LOCALAPPDATA", ".localappdata"),),
    userdata_dirname="Claude",
)
CODEX = App(
    key="codex", display="Codex",
    package_filter="*Codex*", publisher_hash="2p2nqsd0c76g0",
    # The package's entry point is app/ChatGPT.exe (see the AppxManifest
    # <Application Executable="app/ChatGPT.exe">), NOT app/Codex.exe. Codex.exe
    # is the updater trampoline (windows_update_trampoline) and carries a
    # process trust label (SID S-1-19-512-4096) that strips execute rights from
    # ordinary processes: CreateProcess on it fails with WinError 5 even though
    # the file is readable and the ACL grants Users ReadAndExecute.
    package_prefix="OpenAI.Codex_", exe_name="ChatGPT.exe",
    profiles_dirname="CodexProfiles",
    env_overrides=(
        # CLI auth (~/.codex/auth.json) — keeps OpenAI sign-in per profile.
        ("CODEX_HOME", ".codex"),
        # Electron userData path — Codex reads this BEFORE its singleton
        # check, so each profile gets its own Electron lock scope and runs
        # truly in parallel. See app.asar bootstrap.js.
        ("CODEX_ELECTRON_USER_DATA_PATH", "electron"),
    ),
)
APPS: dict[str, App] = {a.key: a for a in (CLAUDE, CODEX)}

INVALID_CHARS = '<>:"/\\|?*'
NO_WINDOW = 0x08000000
DETACHED_FLAGS = 0x00000008 | 0x00000200

_exe_cache: dict[str, Path | None] = {}


def _app_dir() -> Path:
    """Directory holding state files. Frozen exe: next to .exe. Source: next to engine.py."""
    home = os.environ.get("AI_MULTI_INSTANCE_HOME")  # set by backend.py to reuse another install's profiles
    if home:
        return Path(home).resolve()
    if getattr(sys, "frozen", False):
        return Path(sys.executable).resolve().parent
    return Path(__file__).resolve().parent


PROJECT_DIR = _app_dir()
RUNTIME_DIR = PROJECT_DIR / "data"
LAUNCHER = PROJECT_DIR / "launcher.pyw"
LAUNCHER_EXE = PROJECT_DIR / "launcher.exe"
STATE_FILE = RUNTIME_DIR / "state.json"
# The folder holding the program itself. Updates only ever touch this one: PROJECT_DIR
# may point at another installation whose profiles are being reused.
CODE_DIR = Path(sys.executable if getattr(sys, "frozen", False) else __file__).resolve().parent
# Quotax version. A release is tagged v<MANAGER_VERSION> and CI checks that both match.
MANAGER_VERSION = "3.5.0"
_GITHUB_REPO = "Karmadibsa/quotax"
_GITHUB_URL = f"https://github.com/{_GITHUB_REPO}"
# Development only: the project Quotax comes from, and the last version merged from it.
# Never queried or offered to users, so upstream files cannot replace the fork's files.
UPSTREAM_REPO = "Zoltak-Dev/ai-multi-instance"
UPSTREAM_VERSION = "2.1.0"
# What makes a Git checkout outdated. "app" is compared as a whole folder.
_SOURCE_UPDATE_FILES = {"main.py", "engine.py", "usage.py", "launcher.pyw", "afk.py",
                        "backend.py", "activity.py", "opencode.py", "alerts.py", "diagnostic.py", "discovery.py", "history.py", "backup.py", "scheduler.py", "relaunch.py", "preflight.py", "build.bat", "app"}
# Release ZIP updates.
_ZIP_ROOT = "Multi-Claude/"
_ZIP_REQUIRED = ("Quotax.exe", "backend.py", "activity.py", "opencode.py", "alerts.py", "diagnostic.py", "discovery.py", "history.py", "backup.py", "scheduler.py", "relaunch.py", "preflight.py", "engine.py", "usage.py",
                 "main.py", "afk.py", "launcher.pyw")
_USER_DIRS = ("ClaudeProfiles", "CodexProfiles", "data")
_BACKUP_DIRNAME = "previous-version"
_MAX_UPDATE_BYTES = 200 * 1024 * 1024


# --- Consolidated state (state.json) -------------------------------------- #
def _load_state() -> dict:
    try:
        state = json.loads(STATE_FILE.read_text(encoding="utf-8"))
        return state if isinstance(state, dict) else {}
    except (OSError, ValueError):
        return {}


def _save_state(state: dict) -> None:
    _write_atomic(STATE_FILE, json.dumps(state, indent=2).encode("utf-8"))


@contextmanager
def file_lock(path: Path):
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("a+b") as lock:
        msvcrt.locking(lock.fileno(), msvcrt.LK_LOCK, 1)
        yield


def sort_by_usage() -> bool:
    return _load_state().get("sort_by_usage") is True


def set_sort_by_usage(enabled: bool) -> None:
    with file_lock(STATE_FILE.with_suffix(".lock")):
        state = _load_state()
        state["sort_by_usage"] = enabled
        _save_state(state)


USAGE_VIEWS = ("compact", "details", "hidden")


def usage_view() -> str:
    view = _load_state().get("usage_view")
    return view if view in USAGE_VIEWS else "compact"


def set_usage_view(view: str) -> None:
    with file_lock(STATE_FILE.with_suffix(".lock")):
        state = _load_state()
        state["usage_view"] = view
        _save_state(state)


# Current app (mutable via set_app). PROFILES_DIR mirrors it for cleaner reads.
_current: App = CLAUDE
PROFILES_DIR: Path = PROJECT_DIR / CLAUDE.profiles_dirname


def current_app() -> App:
    return _current


def set_app(app: App, *, persist: bool = True) -> None:
    global _current, PROFILES_DIR
    _current = app
    PROFILES_DIR = PROJECT_DIR / app.profiles_dirname
    if persist:
        try:
            with file_lock(STATE_FILE.with_suffix(".lock")):
                state = _load_state()
                state["selected_app"] = app.key
                _save_state(state)
        except OSError:
            pass


def _restore_selected_app() -> None:
    key = _load_state().get("selected_app")
    if isinstance(key, str) and key in APPS and key != _current.key:
        set_app(APPS[key], persist=False)


def initialize_runtime() -> None:
    """Move the old root-level files before the manager starts using them."""
    names = ("state.json", "usage_cache.json", "launch-count.db")
    if any((PROJECT_DIR / name).is_file() and not (RUNTIME_DIR / name).exists() for name in names):
        with file_lock(STATE_FILE.with_suffix(".lock")):
            for name in names:
                old = PROJECT_DIR / name
                new = RUNTIME_DIR / name
                if old.is_file() and not new.exists():
                    old.rename(new)
            if not (PROJECT_DIR / "state.json").exists():
                try:
                    (PROJECT_DIR / "state.lock").unlink(missing_ok=True)
                except OSError:
                    pass
    _restore_selected_app()


def _load_launch_state() -> dict:
    state = _load_state()
    legacy = STATE_FILE.with_name("launch-count.db")
    if "launch_count" in state or not legacy.is_file():
        return state

    # Read the old counter once. All subsequent launches use state.json only.
    import sqlite3
    from contextlib import closing

    try:
        with closing(sqlite3.connect(f"{legacy.resolve().as_uri()}?mode=ro", uri=True, timeout=1)) as db:
            count, shown = db.execute("SELECT count, shown FROM launches WHERE id = 1").fetchone() or (0, 0)
    except sqlite3.Error as exc:
        raise OSError("Could not read the old launch counter.") from exc
    state.update(launch_count=count, donation_milestone=shown)
    _save_state(state)
    try:
        legacy.unlink()
    except OSError:
        pass
    return state


def _counter_value(state: dict, key: str) -> int:
    value = state.get(key)
    return value if type(value) is int and value >= 0 else 0


def _record_launch() -> None:
    try:
        with file_lock(STATE_FILE.with_suffix(".lock")):
            state = _load_launch_state()
            state["launch_count"] = _counter_value(state, "launch_count") + 1
            _save_state(state)
    except OSError:
        pass


def take_launch_milestone() -> int | None:
    try:
        with file_lock(STATE_FILE.with_suffix(".lock")):
            state = _load_launch_state()
            count = _counter_value(state, "launch_count")
            milestone = count // 100
            if milestone > _counter_value(state, "donation_milestone"):
                state["donation_milestone"] = milestone
                _save_state(state)
                return count
    except OSError:
        pass
    return None


def _launcher_invocation(arg: str, app: App | None = None) -> tuple[str, str]:
    """Return (target_executable, args_string) for launcher with `arg`. The
    args string always carries --app=<key> so the launcher routes to the right
    app — defaults to the current one when `app` is omitted."""
    app = app or _current
    arg_prefix = f"--app={app.key} "
    if getattr(sys, "frozen", False):
        return str(LAUNCHER_EXE), f'{arg_prefix}"{arg}"'
    return pythonw_path(), f'"{LAUNCHER}" {arg_prefix}"{arg}"'


# --- Executable discovery ------------------------------------------------- #
def find_app_exe(refresh: bool = False, app: App | None = None) -> Path | None:
    """Locate the app's main exe. MSIX install path changes on every update,
    so query Get-AppxPackage and cache per session."""
    app = app or _current
    cached = _exe_cache.get(app.key)
    if not refresh and cached is not None and cached.is_file():
        return cached

    exe: Path | None = None
    try:
        out = subprocess.run(
            ["powershell", "-NoProfile", "-Command",
             "[Console]::OutputEncoding = [Text.UTF8Encoding]::new(); "
             f"(Get-AppxPackage -Name {app.package_filter}).InstallLocation"],
            capture_output=True, encoding="utf-8", timeout=20, creationflags=NO_WINDOW,
        ).stdout
    except (OSError, subprocess.SubprocessError):
        out = ""
    for line in out.splitlines():
        candidate = Path(line.strip()) / "app" / app.exe_name
        if candidate.is_file():
            exe = candidate
            break

    if exe is None:
        apps = Path(os.environ.get("ProgramFiles", r"C:\Program Files")) / "WindowsApps"
        try:
            for pkg in sorted(apps.glob(f"{app.package_prefix}*__{app.publisher_hash}"), reverse=True):
                candidate = pkg / "app" / app.exe_name
                if candidate.is_file():
                    exe = candidate
                    break
        except OSError:
            pass

    _exe_cache[app.key] = exe
    return exe


def app_version(exe: Path | None) -> str:
    if exe is None:
        return ""
    try:
        return exe.parent.parent.name.split("_")[1]
    except IndexError:
        return "?"


def saved_client_versions() -> dict[App, str]:
    state = _load_state()
    versions: dict[App, str] = {}
    for app in APPS.values():
        version = state.get(f"{app.key}_client_version")
        if isinstance(version, str) and re.fullmatch(r"(?:[0-9]+(?:\.[0-9]+){3}|\?)?", version):
            versions[app] = version
    return versions


def save_client_version(app: App, version: str) -> None:
    key = f"{app.key}_client_version"
    with file_lock(STATE_FILE.with_suffix(".lock")):
        state = _load_state()
        if state.get(key) != version:
            state[key] = version
            _save_state(state)


def _github_data(endpoint: str) -> dict | list | None:
    request = urllib.request.Request(
        f"https://api.github.com/repos/{_GITHUB_REPO}/{endpoint}",
        headers={"Accept": "application/vnd.github+json", "User-Agent": f"multi-claude/{MANAGER_VERSION}"},
    )
    try:
        with urllib.request.urlopen(request, timeout=5) as response:
            return json.loads(response.read())
    except (HTTPException, OSError, ValueError):
        return None


def _newest_release() -> tuple[str, dict] | None:
    """Newest stable Quotax release above this version that ships its ZIP."""
    releases = _github_data("releases?per_page=30")
    if not isinstance(releases, list):
        return None
    newest = tuple(map(int, MANAGER_VERSION.split(".")))
    found = None
    for release in releases:
        if not isinstance(release, dict) or release.get("draft") or release.get("prerelease"):
            continue
        tag = release.get("tag_name")
        if not isinstance(tag, str) or not re.fullmatch(r"v[0-9]{1,8}\.[0-9]{1,8}\.[0-9]{1,8}", tag):
            continue
        version = tuple(map(int, tag[1:].split(".")))
        assets = release.get("assets")
        if version <= newest or not isinstance(assets, list):
            continue
        for asset in assets:
            if isinstance(asset, dict) and asset.get("name") == f"Multi-Claude-{tag}.zip":
                newest, found = version, (tag, asset)
    return found


def _release_update() -> tuple[str, str] | None:
    release = _newest_release()
    if release is None:
        return None
    return f"Version {release[0]}", f"{_GITHUB_URL}/releases/tag/{release[0]}"


def newest_release() -> tuple[str, str, bool] | None:
    """(version, release page, whether this copy can install it by itself), or None when up to date or offline."""
    release = _newest_release()
    if release is None:
        return None
    tag = release[0]
    return tag[1:], f"{_GITHUB_URL}/releases/tag/{tag}", not _is_checkout() and can_auto_update()


def _source_file_hashes(revision: str) -> dict[str, str] | None:
    tree = _github_data(f"git/trees/{revision}")
    if not isinstance(tree, dict) or tree.get("truncated"):
        return None
    entries = tree.get("tree")
    if not isinstance(entries, list):
        return None
    files = {}
    for entry in entries:
        if not isinstance(entry, dict):
            return None
        path = entry.get("path")
        if not isinstance(path, str):
            return None
        if path not in _SOURCE_UPDATE_FILES:
            continue
        sha = entry.get("sha")
        if entry.get("type") != ("tree" if path == "app" else "blob") or not isinstance(sha, str) or not re.fullmatch(r"[0-9a-f]{40}", sha):
            return None
        files[path] = sha
    return files


def _git(*args: str, timeout: int = 3) -> str:
    env = dict(os.environ, GIT_TERMINAL_PROMPT="0", GCM_INTERACTIVE="Never")
    return subprocess.run(
        ["git", *args], cwd=CODE_DIR, check=True, stdin=subprocess.DEVNULL,
        capture_output=True, encoding="utf-8", errors="replace", timeout=timeout,
        creationflags=NO_WINDOW, env=env,
    ).stdout.strip()


def _is_checkout() -> bool:
    """A Git checkout is a development copy; anything else is an installed release."""
    return not getattr(sys, "frozen", False) and (CODE_DIR / ".git").exists()


def _source_update() -> tuple[str, str] | None:
    try:
        head = _git("rev-parse", "--verify", "HEAD")
    except (OSError, subprocess.SubprocessError):
        return None
    if not re.fullmatch(r"[0-9a-f]{40}", head):
        return None
    comparison = _github_data(f"compare/main...{head}?per_page=1")
    if not isinstance(comparison, dict) or comparison.get("status") not in ("behind", "diverged"):
        return None
    base = comparison.get("base_commit")
    upstream = base.get("sha") if isinstance(base, dict) else None
    if not isinstance(upstream, str) or not re.fullmatch(r"[0-9a-f]{40}", upstream):
        return None
    upstream_files = _source_file_hashes(upstream)
    if upstream_files is None:
        return None
    installed_files = _source_file_hashes(head)
    if installed_files is None or installed_files == upstream_files:
        return None
    return f"Source commit {upstream[:7]}", f"{_GITHUB_URL}/compare/{head}...main"


def check_update() -> tuple[str, str] | None:
    return _source_update() if _is_checkout() else _release_update()


def update_download_url(release_url: str) -> str:
    if _is_checkout():
        return _GITHUB_URL
    return release_url.replace("/releases/tag/", "/releases/expanded_assets/", 1)


def can_auto_update() -> bool:
    if _is_checkout():
        return shutil.which("git") is not None
    return not getattr(sys, "frozen", False) and (CODE_DIR / "Quotax.exe").is_file()


def apply_update() -> None:
    """Install the update the user accepted, according to how this copy was installed."""
    if _is_checkout():
        apply_source_update()
    else:
        apply_release_update()


def _require_clean_main() -> None:
    if _git("branch", "--show-current") != "main":
        raise RuntimeError("Switch to the main branch to update automatically.")
    if _git("status", "--porcelain", "--untracked-files=normal"):
        raise RuntimeError("Resolve your local changes before updating.")


def apply_source_update() -> None:
    """Fast-forward the manager's Git checkout after the user chooses Update."""
    if not _is_checkout() or not can_auto_update():
        raise RuntimeError("Automatic updates require a Git checkout and Git.")
    official_remotes = (_GITHUB_URL, f"git@github.com:{_GITHUB_REPO}",
                        f"ssh://git@github.com/{_GITHUB_REPO}")
    try:
        if Path(_git("rev-parse", "--show-toplevel")).resolve() != CODE_DIR.resolve():
            raise RuntimeError("Git's working directory does not match this installation.")
        origin = _git("remote", "get-url", "origin").lower().rstrip("/").removesuffix(".git")
        if origin not in {url.lower() for url in official_remotes}:
            raise RuntimeError("Set origin to the official GitHub repository to update automatically.")
        _require_clean_main()
        _git("fetch", "--no-tags", "--no-recurse-submodules", "origin", "refs/heads/main", timeout=45)
        upstream = _git("rev-parse", "--verify", "FETCH_HEAD^{commit}")
        if not re.fullmatch(r"[0-9a-f]{40}", upstream):
            raise RuntimeError("Git could not verify the update commit.")
        _require_clean_main()
        try:
            _git("merge-base", "--is-ancestor", "HEAD", upstream)
        except subprocess.CalledProcessError as exc:
            raise RuntimeError("Your local main branch cannot be fast-forwarded to GitHub.") from exc
        _git("merge", "--ff-only", "--no-autostash", "--no-overwrite-ignore", upstream, timeout=30)
    except subprocess.TimeoutExpired as exc:
        raise RuntimeError("The Git update timed out. Try again.") from exc
    except (OSError, subprocess.SubprocessError) as exc:
        raise RuntimeError("Git could not finish the update. Check the repository and try again.") from exc


def _download(url: str, expected_sha256: str, target: Path) -> None:
    digest, size = hashlib.sha256(), 0
    request = urllib.request.Request(url, headers={"User-Agent": f"multi-claude/{MANAGER_VERSION}"})
    try:
        with urllib.request.urlopen(request, timeout=30) as response, target.open("wb") as output:
            while chunk := response.read(1 << 16):
                size += len(chunk)
                if size > _MAX_UPDATE_BYTES:
                    raise RuntimeError("The download is larger than expected. Nothing was changed.")
                digest.update(chunk)
                output.write(chunk)
    except (HTTPException, OSError, ValueError) as exc:
        raise RuntimeError("The download failed. Nothing was changed.") from exc
    if digest.hexdigest() != expected_sha256:
        raise RuntimeError("The download does not match its SHA-256. Nothing was changed.")


def _unpack_release(archive_path: Path, staging: Path, version: str) -> list[str]:
    """Check the whole ZIP, then extract it aside. Returns the paths relative to the program folder."""
    refused = "The release archive is invalid or incomplete. Nothing was changed."
    protected = {name.casefold() for name in (*_USER_DIRS, _BACKUP_DIRNAME, _BACKUP_DIRNAME + ".new")}
    try:
        with zipfile.ZipFile(archive_path) as archive:
            members = [info for info in archive.infolist() if not info.is_dir()]
            if sum(info.file_size for info in members) > _MAX_UPDATE_BYTES:
                raise RuntimeError(refused)
            names, seen = [], set()
            for info in members:
                name = info.filename.removeprefix(_ZIP_ROOT)
                parts = name.split("/")
                # Windows drops trailing dots and spaces and accepts short names (CLAUDE~1).
                if (name == info.filename or name.casefold() in seen
                        or parts[0].casefold() in protected or "~" in parts[0]
                        or any(not part or part != part.rstrip(". ") or set(part) & set('\\:*?"<>|')
                               for part in parts)):
                    raise RuntimeError(refused)
                seen.add(name.casefold())
                names.append(name)
                path = staging / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(archive.read(info))
        if any(name not in names for name in _ZIP_REQUIRED):
            raise RuntimeError(refused)
        source = (staging / "engine.py").read_text(encoding="utf-8")
    except (OSError, ValueError, zipfile.BadZipFile, zlib.error, NotImplementedError) as exc:
        raise RuntimeError(refused) from exc
    if not re.search(rf'^MANAGER_VERSION = "{re.escape(version)}"', source, re.M):
        raise RuntimeError(refused)
    return names


def _replace_files(staging: Path, names: list[str]) -> None:
    """Swap the program files, keeping the old ones. Any failure puts everything back.

    Files are moved rather than overwritten: Windows allows renaming a running program.
    """
    backup = CODE_DIR / (_BACKUP_DIRNAME + ".new")
    if backup.exists():
        raise RuntimeError(f"An earlier update stopped midway. Restore or delete {backup}, then retry.")
    done: list[tuple[Path, Path | None]] = []
    try:
        for name in names:
            target, saved = CODE_DIR / name, None
            if target.is_dir():
                raise IsADirectoryError(str(target))
            if target.exists():
                saved = backup / name
                saved.parent.mkdir(parents=True, exist_ok=True)
                os.replace(target, saved)
            done.append((target, saved))
            target.parent.mkdir(parents=True, exist_ok=True)
            os.replace(staging / name, target)
    except BaseException as exc:
        stuck = False
        for target, saved in reversed(done):
            try:
                if saved is None:
                    target.unlink(missing_ok=True)
                else:
                    os.replace(saved, target)
            except OSError:
                stuck = True
        if stuck:
            raise RuntimeError(f"The update failed. Copy the files from {backup} back by hand.") from exc
        shutil.rmtree(backup, ignore_errors=True)
        if isinstance(exc, OSError):
            raise RuntimeError("A file could not be replaced. Nothing was changed.") from exc
        raise
    previous = CODE_DIR / _BACKUP_DIRNAME
    try:
        if previous.exists():
            shutil.rmtree(previous)
        os.replace(backup, previous)
    except OSError:
        pass  # the new version is in place; the old files stay in the ".new" folder


def apply_release_update() -> None:
    """Replace an installed release with the newest one. Profiles and data/ are never touched."""
    if _is_checkout() or not can_auto_update():
        raise RuntimeError("Download the new version from GitHub to update this copy.")
    release = _newest_release()
    if release is None:
        raise RuntimeError("Could not reach the new version on GitHub. Nothing was changed.")
    tag, asset = release
    url, digest = asset.get("browser_download_url"), asset.get("digest")
    if (not isinstance(url, str) or not url.startswith(f"{_GITHUB_URL}/releases/download/{tag}/")
            or not isinstance(digest, str) or not re.fullmatch(r"sha256:[0-9a-f]{64}", digest)):
        raise RuntimeError("This release cannot be verified. Download it from GitHub instead.")
    temp = None
    try:
        temp = Path(tempfile.mkdtemp(prefix=".update-", dir=CODE_DIR))
        _download(url, digest.removeprefix("sha256:"), temp / "release.zip")
        _replace_files(temp / "files", _unpack_release(temp / "release.zip", temp / "files", tag[1:]))
    except OSError as exc:
        raise RuntimeError("Could not write in the program folder. Nothing was changed.") from exc
    finally:
        if temp is not None:
            shutil.rmtree(temp, ignore_errors=True)


# --- Profiles ------------------------------------------------------------- #
def list_profiles(profiles_dir: Path | None = None) -> list[Path]:
    profiles_dir = profiles_dir or PROFILES_DIR
    if not profiles_dir.is_dir():
        return []
    return sorted((d for d in profiles_dir.iterdir() if d.is_dir()),
                  key=lambda p: p.name.lower())


MAX_PROFILE_NAME = 80
_REPARSE_POINT = 0x400  # FILE_ATTRIBUTE_REPARSE_POINT: symlink, junction, mount point


def is_reparse_point(path: Path) -> bool:
    """True for a symlink or NTFS junction, without following it."""
    try:
        info = os.lstat(path)
    except OSError:
        return False
    return stat.S_ISLNK(info.st_mode) or bool(getattr(info, "st_file_attributes", 0) & _REPARSE_POINT)


def valid_profile_name(name: str) -> bool:
    if not isinstance(name, str) or len(name) > MAX_PROFILE_NAME:
        return False
    reserved = {"CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"}
    reserved.update(f"{prefix}{digit}" for prefix in ("COM", "LPT")
                    for digit in "123456789¹²³")
    return (bool(name) and name == name.strip() and not name.endswith(".")
            and not any(c in INVALID_CHARS or ord(c) < 32 for c in name)
            and name.split(".", 1)[0].rstrip().upper() not in reserved)


def _profile_path(name: str, profiles_dir: Path | None = None) -> Path:
    if not valid_profile_name(name):
        raise ValueError(f"Invalid profile name: {name!r}")
    profiles_dir = profiles_dir or PROFILES_DIR
    profile = profiles_dir / name
    # Comparing the whole path also rejects links and 8.3 names that lead to another profile.
    if is_reparse_point(profile) or not _same_path(profile.resolve(), profiles_dir.resolve() / name):
        raise ValueError(f"Profile must be a directory inside {profiles_dir}")
    return profile


def _same_path(a: Path, b: Path) -> bool:
    return os.path.normcase(a) == os.path.normcase(b)


def create_profile(name: str) -> Path:
    profile = _profile_path(name)
    profile.mkdir(parents=True, exist_ok=True)
    return profile


def _force_rw(func, path, _exc):
    """rmtree error handler: clear read-only bit (Git pack .idx files set it) and retry."""
    os.chmod(path, stat.S_IWRITE)
    func(path)


def _rmtree(path: Path) -> None:
    """Delete a folder tree. A junction or symlink inside is removed itself, never followed."""
    if is_reparse_point(path):
        _unlink_reparse(path)
        return
    for entry in os.scandir(path):
        child = Path(entry.path)
        if is_reparse_point(child):
            _unlink_reparse(child)
        elif entry.is_dir(follow_symlinks=False):
            _rmtree(child)
        else:
            try:
                child.unlink()
            except PermissionError:
                os.chmod(child, stat.S_IWRITE)  # Git pack files are read-only
                child.unlink()
    try:
        path.rmdir()
    except PermissionError:
        os.chmod(path, stat.S_IWRITE)
        path.rmdir()


def _unlink_reparse(path: Path) -> None:
    """Remove the link only. rmdir drops a junction or directory symlink, unlink a file symlink."""
    try:
        os.rmdir(path)
    except OSError:
        os.unlink(path)


def trash_dir() -> Path:
    return RUNTIME_DIR / "deleted-profiles"


def purge_trash() -> None:
    """Finish deleting what an earlier delete could not remove (locked file, crash)."""
    folder = trash_dir()
    if not folder.is_dir() or is_reparse_point(folder):
        return
    for item in folder.iterdir():
        try:
            _rmtree(item)
        except OSError:
            pass


def _delete_folder_safely(path: Path) -> None:
    """Move to the recycle folder first, so the profile disappears at once, then empty it."""
    folder = trash_dir()
    if is_reparse_point(folder):
        raise ValueError("The recycle folder must not be a link.")
    folder.mkdir(parents=True, exist_ok=True)
    target = folder / f"{path.name}-{os.getpid()}-{time.time_ns()}"
    try:
        os.replace(path, target)
    except OSError:
        _rmtree(path)  # another volume, or the move was refused: delete in place
        return
    try:
        _rmtree(target)
    except OSError:
        pass  # purge_trash retries later; the profile itself is already gone


def delete_profile(name: str) -> None:
    profile = _profile_path(name)
    if profile.exists() or is_reparse_point(profile):
        _delete_folder_safely(profile)
    purge_trash()
    lnk = desktop_dir() / shortcut_filename(name)
    if lnk.exists() and not is_reparse_point(lnk):
        try:
            lnk.unlink()
        except OSError:
            pass


def _rename_conflicts(src: Path, dst: Path) -> bool:
    # Windows resolves a case-only rename to the existing item.
    return dst.is_symlink() or (dst.exists() and not (src == dst and src.exists() and src.samefile(dst)))


def rename_profile(old: str, new: str) -> None:
    src, dst = _profile_path(old), _profile_path(new)
    if old == new:
        return
    if not src.is_dir():
        raise FileNotFoundError(f"Profile not found: {old}")
    if _rename_conflicts(src, dst):
        raise FileExistsError(f"A profile named {new!r} already exists.")

    desktop = desktop_dir()
    old_link, new_link = desktop / shortcut_filename(old), desktop / shortcut_filename(new)
    if _rename_conflicts(old_link, new_link):
        raise FileExistsError(f"A desktop item named {new_link.name!r} already exists.")
    if old_link.is_symlink() or (old_link.exists() and not old_link.is_file()):
        raise ValueError(f"{old_link.name!r} is not a shortcut file.")
    original = old_link.read_bytes() if old_link.is_file() else None

    src.rename(dst)
    if original is None:
        return
    try:
        _save_shortcut(old_link, *_launcher_invocation(new), replace=True)
        old_link.rename(new_link)
    except (OSError, subprocess.SubprocessError):
        try:
            if old_link.is_file() and old_link.read_bytes() != original:
                old_link.write_bytes(original)
        finally:
            dst.rename(src)
        raise
    _notify_shortcut_rename(old_link, new_link)


# --- Running processes ---------------------------------------------------- #
def _processes(*apps: App) -> list[tuple[App, int, str, str]]:
    """Read process details for the requested apps in one Windows query."""
    by_name = {app.exe_name.lower(): app for app in apps}
    filter_expr = " OR ".join(f"Name='{app.exe_name}'" for app in apps)
    try:
        out = subprocess.run(
            ["powershell", "-NoProfile", "-Command",
             "[Console]::OutputEncoding = [Text.UTF8Encoding]::new(); "
             f'Get-CimInstance Win32_Process -Filter "{filter_expr}" -ErrorAction Stop '
             '| ForEach-Object { "$($_.Name)|$($_.ProcessId)|$($_.ExecutablePath)|$($_.CommandLine)" }'],
            capture_output=True, encoding="utf-8", timeout=10, creationflags=NO_WINDOW, check=True,
        )
    except (OSError, subprocess.SubprocessError) as exc:
        names = " or ".join(app.display for app in apps)
        raise RuntimeError(f"Could not check which {names} instances are running. Try again.") from exc
    procs: list[tuple[App, int, str, str]] = []
    for line in out.stdout.splitlines():
        parts = line.split("|", 3)
        if len(parts) != 4:
            continue
        name, pid_str, exe_path, cmd = parts
        app = by_name.get(name.lower())
        if app is not None and pid_str.strip().isdigit():
            procs.append((app, int(pid_str), exe_path, cmd))
    return procs


def _kill_pids(pids: list[int]) -> int:
    killed = 0
    for pid in pids:
        try:
            r = subprocess.run(
                ["taskkill", "/PID", str(pid), "/T", "/F"],
                capture_output=True, timeout=10, creationflags=NO_WINDOW,
            )
            if r.returncode == 0:
                killed += 1
        except (OSError, subprocess.SubprocessError):
            pass
    return killed


def _user_data_dir(command: str) -> Path | None:
    # Windows may quote the entire argument or just its value. Splitting on
    # whitespace truncates profile names like "Work account" to "Work".
    match = re.search(
        r'(?:^|\s)(?:"--user-data-dir=([^"]*)"|--user-data-dir=(?:"([^"]*)"|(\S+))'
        r'|--user-data-dir\s+(?:"([^"]*)"|(\S+)))', command, re.IGNORECASE)
    value = next((part for part in match.groups() if part), None) if match else None
    return Path(value) if value else None


InstancePids = tuple[dict[str, list[int]], list[int]]


def _running_instances(roots: dict[App, Path], processes=None) -> dict[App, InstancePids]:
    instances: dict[App, InstancePids] = {app: ({}, []) for app in roots}
    for app, pid, exe_path, cmd in (processes or _processes)(*roots):
        profiles, main = instances[app]
        data = _user_data_dir(cmd)
        if data is None:
            if "--type=" not in cmd.lower() and _is_packaged_exe(exe_path, app):
                main.append(pid)
        elif data.parent == roots[app]:
            profiles.setdefault(data.name, []).append(pid)
    return instances


def running_instances(app: App | None = None) -> InstancePids:
    """Return isolated profile PIDs and main-instance PIDs for one app."""
    if app is None:
        app, profiles_root = _current, PROFILES_DIR
    else:
        profiles_root = PROJECT_DIR / app.profiles_dirname
    return _running_instances({app: profiles_root})[app]


def all_running_instances(processes=None) -> dict[App, InstancePids]:
    """`processes` may replace the PowerShell query with a cheaper one that returns the same rows."""
    return _running_instances({app: PROJECT_DIR / app.profiles_dirname for app in APPS.values()}, processes)


def running_profiles() -> dict[str, list[int]]:
    return running_instances()[0]


def close_profile(name: str, *, wait: float = 0.0) -> int:
    """Close a profile's window, optionally requiring its processes to exit."""
    killed = _kill_pids(running_profiles().get(name, []))
    deadline = time.monotonic() + wait
    while wait > 0 and running_profiles().get(name):
        if time.monotonic() >= deadline:
            raise RuntimeError(f"'{name}' could not be closed.")
        time.sleep(0.5)
    return killed


def _instance_pids(app: App, names: list[str] | None) -> list[int]:
    """Processus de l'instance principale (names=None) ou des profils nommés, Codex partagé compris."""
    profiles, main = running_instances(app)
    if names is None:
        return list(main)
    pids = [pid for name in names for pid in profiles.get(name, [])]
    if main and app is CODEX and main_codex_profile(PROJECT_DIR / app.profiles_dirname) in names:
        pids.extend(main)
    return pids


def close_instances(app: App, names: list[str] | None) -> int:
    return _kill_pids(_instance_pids(app, names))


def wait_instances(app: App, names: list[str] | None, *, running: bool, wait: float = 20.0,
                   poll: float = 0.5) -> bool:
    """Attend que l'instance ait disparu (running=False) ou soit apparue (running=True)."""
    deadline = time.monotonic() + wait
    while True:
        if bool(_instance_pids(app, names)) == running:
            return True
        if time.monotonic() >= deadline:
            return False
        time.sleep(poll)


def restart_instance(app: App, names: list[str] | None, launch: Callable[[], object], *,
                     wait: float = 20.0, poll: float = 0.5) -> None:
    """Ferme l'instance, attend que ses processus soient partis, la rouvre puis vérifie qu'elle tourne.
    `launch` ouvre le même profil. Rien n'est rouvert si la fermeture n'a pas abouti : pas de doublon."""
    close_instances(app, names)
    if not wait_instances(app, names, running=False, wait=wait, poll=poll):
        raise RuntimeError("Le compte n'a pas pu être fermé : il est resté ouvert.")
    launch()
    if not wait_instances(app, names, running=True, wait=wait, poll=poll):
        raise RuntimeError("Le compte a été fermé mais ne s'est pas rouvert : ouvre-le à la main.")


def profile_env(name: str) -> dict[str, str]:
    """Return the environment Popen should use for `name` under the current app.
    Adds every per-profile env override defined on the app (e.g. CODEX_HOME,
    CODEX_ELECTRON_USER_DATA_PATH)."""
    env = dict(os.environ)
    profile = _profile_path(name)
    for var, sub in _current.env_overrides:
        target = profile / sub
        target.mkdir(parents=True, exist_ok=True)
        env[var] = str(target)
    return env


def launch_profile(name: str, exe: Path | None = None) -> None:
    data_dir = _profile_path(name)
    exe = preflight.check_launch(_current.display, name, exe or find_app_exe(), data_dir)
    if _current is CLAUDE:
        if any((folder / _ADOPT_DIR).exists() for folder in (data_dir, _relocated_userdata(data_dir))):
            with claude_snapshot_lock():  # refuses while a sign-in is writing this profile
                _recover_profile(data_dir)
    env = profile_env(name)
    if _current is CODEX:
        cli = exe.parent / "resources" / "codex.exe"
        if cli.is_file():
            env["CODEX_CLI_PATH"] = str(cli)
    subprocess.Popen(
        [str(exe), f"--user-data-dir={data_dir}"],
        env=env,
        creationflags=DETACHED_FLAGS, close_fds=True,
        stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
    )


# --- Codex account switching ---------------------------------------------- #

def shared_codex_history(app: App | None = None) -> bool:
    return (app or _current) is CODEX and _load_state().get("codex_shared_history", True) is True


def toggle_codex_history() -> bool:
    with _codex_switch_lock(), file_lock(STATE_FILE.with_suffix(".lock")):
        state = _load_state()
        shared = state.get("codex_shared_history", True) is not True
        state["codex_shared_history"] = shared
        main = codex_main_home() / "auth.json"
        detached = None if shared else _detach_main_codex_profile(main)
        try:
            _save_state(state)
        except OSError:
            if detached is not None:
                data, mtime = detached
                _write_atomic(main, data, mtime_ns=mtime)
            raise
        return shared


def attach_codex_profile(name: str) -> None:
    """Load a saved login into Codex's closed main slot."""
    with _codex_switch_lock():
        if not shared_codex_history():
            raise RuntimeError("Switch to Shared history before attaching a profile.")
        target, data, identity = _read_profile_login(name)
        main = codex_main_home() / "auth.json"
        try:
            previous, active = _codex_auth(main)
        except FileNotFoundError:
            previous, active = None, None
        else:
            if active is None:
                raise RuntimeError("Shared history mode requires a ChatGPT login on the main Codex profile.")
            if _match_main_codex_profile(previous, active) is not None:
                raise RuntimeError("A profile is already loaded in the main Codex instance.")

        running, main_pids = running_instances()
        if main_pids:
            raise RuntimeError("Close the main Codex instance first, then try again.")
        matches = list(_matching_codex_profiles(identity))
        if any(other.casefold() != name.casefold() and saved == data for other, _, saved in matches):
            raise RuntimeError("Another profile has the same Codex login. Sign in again before attaching.")
        _check_codex_profiles_closed(matches, running)
        if previous is not None and active is not None:
            _save_outgoing_codex_auth(previous, active, main, running)
        mtime = target.stat().st_mtime_ns
        latest = main.read_bytes() if main.exists() else None
        if latest != previous or target.read_bytes() != data:
            raise RuntimeError("A Codex login changed while attaching the profile. Try again.")
        _write_atomic(main, data, mtime_ns=mtime)


def detach_codex_profile(*, expected_profile: str | None = None) -> bool:
    """Remove the named account from Codex's main slot in shared-history mode."""
    with _codex_switch_lock():
        return shared_codex_history() and _detach_main_codex_profile(
            codex_main_home() / "auth.json", expected_profile=expected_profile,
        ) is not None


def codex_main_home() -> Path:
    return Path.home() / ".codex"


def _restrict_to_current_user(path: Path) -> None:
    """Best effort: drop inherited rights and keep only the current Windows user (and SYSTEM)."""
    user = os.environ.get("USERNAME")
    if not user:
        return
    domain = os.environ.get("USERDOMAIN")
    account = f"{domain}\\{user}" if domain else user
    try:
        subprocess.run(["icacls", str(path), "/inheritance:r", "/grant:r", f"{account}:F", "/grant:r", "*S-1-5-18:F"],
                       capture_output=True, timeout=15, creationflags=NO_WINDOW, check=False)
    except (OSError, subprocess.SubprocessError):
        pass


def _write_atomic(path: Path, data: bytes, *, mtime_ns: int | None = None, private: bool = False) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = tempfile.NamedTemporaryFile(dir=path.parent, delete=False)
    pending = Path(temporary.name)
    try:
        with temporary:
            temporary.write(data)
            temporary.flush()
            os.fsync(temporary.fileno())
        if mtime_ns is not None:
            os.utime(pending, ns=(mtime_ns, mtime_ns))
        if private:
            _restrict_to_current_user(pending)
        pending.replace(path)
    finally:
        pending.unlink(missing_ok=True)


def _codex_auth(path: Path) -> tuple[bytes, tuple[str, str] | None]:
    data = path.read_bytes()
    try:
        auth = json.loads(data)
    except ValueError:
        return data, None
    return data, _codex_identity(auth)


def _codex_identity(auth: object) -> tuple[str, str] | None:
    try:
        tokens = auth["tokens"]
        if not all(tokens[key] for key in ("access_token", "refresh_token", "id_token")):
            return None
        payload = tokens["id_token"].split(".")[1]
        claims = json.loads(base64.urlsafe_b64decode(payload + "=" * (-len(payload) % 4)))
        # Use signed-in user and workspace claims as a local lookup key only.
        subject = claims.get("sub")
        workspace = tokens.get("account_id") or ""
        if isinstance(subject, str) and subject and isinstance(workspace, str):
            return subject, workspace
    except (ValueError, TypeError, KeyError, AttributeError, IndexError):
        pass
    return None


@contextmanager
def _try_file_lock(path: Path, busy_message: str):
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("a+b") as lock:
        lock.seek(0)
        try:
            msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
        except OSError:
            raise RuntimeError(busy_message) from None
        yield


def _codex_switch_lock():
    return _try_file_lock(codex_main_home() / ".multi-instance.lock",
                          "Another Codex account operation is in progress.")


def claude_snapshot_lock():
    local = Path(os.environ.get("LOCALAPPDATA") or Path.home() / "AppData" / "Local")
    return _try_file_lock(local / ".multi-instance-claude.lock",
                          "A Claude sign-in or recovery is in progress in another window.")


def _codex_default_env() -> dict[str, str]:
    env = dict(os.environ)
    for key in ("CODEX_HOME", "CODEX_ELECTRON_USER_DATA_PATH", "CODEX_CLI_PATH"):
        env.pop(key, None)
    return env


def _codex_profile_auth(name: str, profiles_dir: Path | None = None) -> Path:
    profile = _profile_path(name, profiles_dir)
    if not profile.is_dir():
        raise RuntimeError(f"Codex profile '{name}' does not exist.")
    home = profile / ".codex"
    if not _same_path(home.resolve(), profile.resolve() / ".codex"):
        raise RuntimeError(f"The .codex folder of '{name}' leads outside its profile.")
    return home / "auth.json"


def codex_profile_has_auth(name: str) -> bool:
    return _codex_profile_auth(name).is_file()


def _matching_codex_profiles(
    identity: tuple[str, str], profiles_dir: Path | None = None,
) -> Iterator[tuple[str, Path, bytes]]:
    for profile in list_profiles(profiles_dir):
        try:
            path = _codex_profile_auth(profile.name, profiles_dir)
            data, saved = _codex_auth(path)
        except (OSError, RuntimeError, ValueError):
            continue
        if saved == identity:
            yield profile.name, path, data


def main_codex_profile(profiles_dir: Path | None = None) -> str | None:
    if profiles_dir is None and _current is not CODEX:
        return None
    try:
        data, identity = _codex_auth(codex_main_home() / "auth.json")
    except OSError:
        return None
    if identity is None:
        return None
    profile = _match_main_codex_profile(data, identity, profiles_dir)
    return profile[0] if profile is not None else None


def _match_main_codex_profile(
    data: bytes, identity: tuple[str, str], profiles_dir: Path | None = None,
) -> tuple[str, Path, bytes] | None:
    matches = list(_matching_codex_profiles(identity, profiles_dir))
    if len(matches) == 1:
        return matches[0]
    exact = [match for match in matches if match[2] == data]
    return exact[0] if len(exact) == 1 else None


def _detach_main_codex_profile(main: Path, *, expected_profile: str | None = None) -> tuple[bytes, int] | None:
    try:
        data, identity = _codex_auth(main)
    except FileNotFoundError:
        return None
    if identity is None:
        return None
    match = _match_main_codex_profile(data, identity)
    if match is None:
        return None
    name, target, saved = match
    if expected_profile is not None and name != expected_profile:
        raise RuntimeError("The profile loaded in the main Codex instance changed. Try again.")

    running, main_pids = running_instances()
    if main_pids:
        raise RuntimeError("Close the main Codex instance first, then try again.")
    if target.samefile(main):
        raise RuntimeError(f"Profile '{name}' shares the main auth file. Use a separate profile first.")
    mtime = main.stat().st_mtime_ns
    if main.read_bytes() != data or target.read_bytes() != saved:
        raise RuntimeError("A Codex login changed while detaching the profile. Try again.")
    if data != saved and mtime > target.stat().st_mtime_ns:
        _check_codex_profiles_closed((match,), running)
        _write_atomic(target, data, mtime_ns=mtime)
    main.unlink()
    return data, mtime


def sign_in_codex(name: str, *, cancelled: Callable[[], bool] | None = None) -> None:
    target = _codex_profile_auth(name)
    exe = find_app_exe()
    cli = exe.parent / "resources" / "codex.exe" if exe else None
    if cli is None or not cli.is_file():
        raise RuntimeError("The bundled Codex CLI was not found.")
    with _codex_switch_lock(), tempfile.TemporaryDirectory(prefix=".multi-instance-login-", dir=codex_main_home()) as temp:
        if name in running_profiles():
            raise RuntimeError(f"Close the isolated Codex profile '{name}' before signing in.")
        env = _codex_default_env()
        env["CODEX_HOME"] = temp
        args = [str(cli), "login", "-c", 'cli_auth_credentials_store="file"']
        with subprocess.Popen(args, env=env, stdin=subprocess.DEVNULL) as login:
            try:
                while login.poll() is None:
                    if cancelled is not None and cancelled():
                        raise KeyboardInterrupt
                    time.sleep(0.1)
            finally:
                if login.returncode is None:
                    login.kill()
                    login.wait()
            if login.returncode:
                raise subprocess.CalledProcessError(login.returncode, args)
        data, identity = _codex_auth(Path(temp) / "auth.json")
        if identity is None:
            raise RuntimeError("Codex did not return a ChatGPT account login.")
        _write_atomic(target, data)


def _check_codex_profiles_closed(matches: Iterable[tuple[str, Path, bytes]],
                                 running: dict[str, list[int]]) -> None:
    if not running:
        return
    for name, _, _ in matches:
        if name in running:
            raise RuntimeError(f"Close the isolated Codex profile '{name}' first.")


def _latest_codex_profile(matches: list[tuple[str, Path, bytes]]) -> tuple[str, Path, bytes]:
    return max(matches, key=lambda match: match[1].stat().st_mtime_ns)


def _save_outgoing_codex_auth(data: bytes, identity: tuple[str, str], main: Path,
                              running: dict[str, list[int]], profiles_dir: Path | None = None) -> None:
    matches = list(_matching_codex_profiles(identity, profiles_dir))
    if matches:
        _, path, saved = _latest_codex_profile(matches)
        if saved != data and main.stat().st_mtime_ns > path.stat().st_mtime_ns:
            _check_codex_profiles_closed(matches, running)
            _write_atomic(path, data)
        return
    name = "Original main account"
    suffix = 2
    while ((profiles_dir or PROFILES_DIR) / name).exists():
        name = f"Original main account {suffix}"
        suffix += 1
    _write_atomic(_profile_path(name, profiles_dir) / ".codex" / "auth.json", data)


def _read_profile_login(name: str, profiles_dir: Path | None = None) -> tuple[Path, bytes, tuple[str, str]]:
    target = _codex_profile_auth(name, profiles_dir)
    try:
        data, identity = _codex_auth(target)
    except FileNotFoundError:
        identity = None
    if identity is None:
        raise RuntimeError(f"Select '{name}' in the menu and press 2 to sign in first.")
    return target, data, identity


def _install_shared_codex_login(login: tuple[Path, bytes, tuple[str, str]], main: Path,
                                running: dict[str, list[int]], profiles_dir: Path | None = None,
                                ) -> tuple[bytes | None, int | None] | None:
    """Install a login while the main slot is closed and the switch lock is held."""
    target, data, identity = login
    try:
        previous, active = _codex_auth(main)
        previous_mtime = main.stat().st_mtime_ns
    except FileNotFoundError:
        previous, active, previous_mtime = None, None, None
    if active == identity and (previous == data or previous_mtime >= target.stat().st_mtime_ns):
        return None
    if previous is not None and active != identity:
        if active is None:
            raise RuntimeError("The main Codex login changed during the switch. Try again.")
        _save_outgoing_codex_auth(previous, active, main, running, profiles_dir)
    _write_atomic(main, data)
    return previous, previous_mtime


def launch_account(name: str, exe: Path | None = None, *,
                   confirm_restart: Callable[[frozenset[int]], bool] | None = None,
                   codex_chat: str | None = None) -> bool:
    """Launch a named account using the selected history mode."""
    if not _launch_account(name, exe, confirm_restart, codex_chat):
        return False
    _record_launch()
    return True


def _launch_account(name: str, exe: Path | None,
                    confirm_restart: Callable[[frozenset[int]], bool] | None,
                    codex_chat: str | None = None) -> bool:
    if _current is not CODEX and not codex_chat:
        if not _profile_path(name).is_dir():
            raise RuntimeError(f"{_current.display} profile '{name}' does not exist.")
        launch_profile(name, exe=exe)
        return True

    profiles_dir = PROJECT_DIR / CODEX.profiles_dirname if codex_chat else None
    with _codex_switch_lock():
        login = _read_profile_login(name, profiles_dir)
        target, data, identity = login

        main = codex_main_home() / "auth.json"
        if not (shared_codex_history(CODEX) if codex_chat else shared_codex_history()):
            if codex_chat:
                raise RuntimeError("Choose Shared history to run Codex AFK.")
            _launch_isolated_codex(name, exe, target, identity, main)
            return True

        exe = exe or (find_app_exe(app=CODEX) if codex_chat else find_app_exe())
        if exe is None:
            raise RuntimeError("Codex desktop is not installed.")
        launch_options = {"codex_chat": codex_chat} if codex_chat else {}
        running = running_instances(CODEX)[0] if codex_chat else running_profiles()
        _check_codex_profiles_closed(_matching_codex_profiles(identity, profiles_dir), running)
        if main.is_file():
            previous, active = _codex_auth(main)
            if active is None:
                raise RuntimeError("Shared history mode requires a ChatGPT login on the main Codex profile.")
            if active == identity and (previous == data or main.stat().st_mtime_ns >= target.stat().st_mtime_ns):
                launch_default_slot(exe, **launch_options)
                return True
        slot = {"app": CODEX} if codex_chat else {}
        if close_default_slot(wait=20, confirm_restart=confirm_restart, **slot) is None:
            return False
        replaced = _install_shared_codex_login(login, main, running, profiles_dir)
        try:
            launch_default_slot(exe, **launch_options)
        except OSError:
            if replaced is not None:
                previous, previous_mtime = replaced
                if previous is None:
                    main.unlink()
                else:
                    _write_atomic(main, previous, mtime_ns=previous_mtime)
            raise
        return True


def _launch_isolated_codex(name: str, exe: Path | None, target: Path,
                           identity: tuple[str, str], main: Path) -> None:
    if main.is_file():
        _, active = _codex_auth(main)
        if active == identity:
            if default_slot_running():
                raise RuntimeError("This account is running in the main Codex instance. Close it first.")
            try:
                data, active = _codex_auth(main)
                mtime = main.stat().st_mtime_ns
            except FileNotFoundError:
                active = None
            if active == identity and mtime > target.stat().st_mtime_ns and data != target.read_bytes():
                _write_atomic(target, data, mtime_ns=mtime)
    launch_profile(name, exe=exe)


def launch_main() -> None:
    _launch_main()
    _record_launch()


def _launch_main() -> None:
    if _current is not CODEX:
        launch_default_slot()
        return

    with _codex_switch_lock():
        running, main_pids = running_instances()
        main = codex_main_home() / "auth.json"
        if not main_pids and main.is_file():
            previous, identity = _codex_auth(main)
            if identity is not None:
                matches = list(_matching_codex_profiles(identity))
                _check_codex_profiles_closed(matches, running)
                if matches:
                    _, path, data = _latest_codex_profile(matches)
                    if data != previous and path.stat().st_mtime_ns > main.stat().st_mtime_ns:
                        _write_atomic(main, data)
        launch_default_slot()


# --- Default-slot sign-in (snapshot model) --------------------------------- #
# Browser callbacks normally activate the default instance. Stash its data,
# sign in there, adopt the fresh session into a profile, then restore the main
# session. DPAPI data stays readable under the same Windows user.
#
# Claude has used three layouts: Local/Claude-Data/<family>, the MSIX
# LocalCache/Roaming/Claude directory, and plain Roaming/Claude. The old MSIX
# directory may remain as an empty .user-data-left.<family> marker. Probe the
# contents rather than trusting that a directory exists at the expected path.

BACKUP_SUFFIX = ".mi-backup"

# Left behind in the OLD location when the app relocates its userData.
RELOCATION_MARKER_PREFIX = ".user-data-left"

# Entries that exist only inside a userData dir the app has actually used.
# Any one is sufficient; requiring all of them would be brittle across versions.
_USERDATA_MARKERS = ("Local State", "Preferences", "Network")


def _safe_iterdir(path: Path) -> list[Path]:
    try:
        return list(path.iterdir())
    except OSError:
        return []


def _has_relocation_marker(path: Path) -> bool:
    """True when `path` is a directory the app has MOVED OUT of."""
    return path.is_dir() and any(
        child.name.startswith(RELOCATION_MARKER_PREFIX) for child in _safe_iterdir(path)
    )


def _is_live_userdata(path: Path) -> bool:
    """True only when `path` holds real userData. Existence is NOT enough —
    see the layout note above."""
    if not path.is_dir() or _has_relocation_marker(path):
        return False
    return any((path / marker).exists() for marker in _USERDATA_MARKERS)


def _relocated_userdata(profile: Path) -> Path:
    family = (CLAUDE.package_prefix + CLAUDE.publisher_hash).lower()
    return profile / ".localappdata" / "Claude-Data" / family


def claude_profile_userdata(profile: Path) -> Path:
    relocated = _relocated_userdata(profile)
    return relocated if _is_live_userdata(relocated) else profile


def slot_candidates(app: App) -> list[Path]:
    """Every layout the default slot could use, most recent first. Built
    unconditionally: `backup_dir()` has to resolve the same way before and
    after a stash, when the live directory is temporarily absent."""
    local = Path(os.environ.get("LOCALAPPDATA") or Path.home() / "AppData" / "Local")
    appdata = Path(os.environ.get("APPDATA") or Path.home() / "AppData" / "Roaming")
    family = app.package_prefix + app.publisher_hash
    return [
        local / f"{app.userdata_dirname}-Data" / family.lower(),
        local / "Packages" / family / "LocalCache" / "Roaming" / app.userdata_dirname,
        appdata / app.userdata_dirname,
    ]


def default_slot_dir(app: App | None = None) -> Path | None:
    """Real on-disk userData dir of the app's DEFAULT instance — the only dir
    that can receive the sign-in callback. None when the app has no snapshot
    support, or when no candidate layout actually holds a profile."""
    app = app or _current
    if not app.userdata_dirname:
        return None
    for candidate in slot_candidates(app):
        if _is_live_userdata(candidate):
            return candidate
    return None


def relocated_slot_dirs(app: App | None = None) -> list[Path]:
    """Candidate layouts the app has moved out of. A non-empty result alongside
    `default_slot_dir() is None` means the layout changed and this tool failed
    to follow it — which is the one state where continuing is unsafe."""
    app = app or _current
    if not app.userdata_dirname:
        return []
    return [c for c in slot_candidates(app) if _has_relocation_marker(c)]


def supports_login_snapshot(app: App | None = None) -> bool:
    """Whether this app has a userData dir the snapshot flow understands.
    Deliberately independent of whether a profile is currently signed in —
    an unused install still supports the flow."""
    app = app or _current
    return bool(app.userdata_dirname)


def backup_dir(app: App | None = None) -> Path | None:
    """Where the stash lives. An EXISTING stash wins wherever it sits, so a
    stash taken under one layout survives an app relocation and can still be
    restored."""
    app = app or _current
    if not app.userdata_dirname:
        return None
    candidates = slot_candidates(app)
    for candidate in candidates:
        backup = candidate.with_name(candidate.name + BACKUP_SUFFIX)
        if backup.is_dir():
            return backup
    live = default_slot_dir(app)
    anchor = live if live is not None else candidates[0]
    return anchor.with_name(anchor.name + BACKUP_SUFFIX)


def _is_packaged_exe(exe_path: str, app: App) -> bool:
    """True when `exe_path` is the MSIX desktop app's own binary. Other
    programs share the exe name — Claude Code's CLI is also claude.exe — so
    matching on the name alone would kill unrelated processes. The packaged
    binary always sits at <pkg>\\app\\<exe> under a <package_prefix>* folder,
    whatever the version."""
    p = Path(exe_path.strip())
    try:
        return (p.name.lower() == app.exe_name.lower()
                and p.parent.name.lower() == "app"
                and p.parent.parent.name.startswith(app.package_prefix))
    except OSError:
        return False


def default_slot_pids(app: App | None = None) -> list[int]:
    return (running_instances(app) if app else running_instances())[1]


def close_default_slot(*, wait: float = 0.0,
                       confirm_restart: Callable[[frozenset[int]], bool] | None = None,
                       app: App | None = None) -> int | None:
    """Close the default-slot processes, optionally requiring them to exit."""
    def live_pids() -> list[int]:
        return default_slot_pids(app) if app else default_slot_pids()

    pids = live_pids()
    if pids and confirm_restart is not None:
        approved = frozenset(pids)
        if not confirm_restart(approved):
            return None
        pids = live_pids()
        if pids and frozenset(pids) != approved:
            raise RuntimeError("The main Codex window changed. Try switching again.")
    n = _kill_pids(pids)
    if wait > 0:
        deadline = time.monotonic() + wait
        while live_pids():
            if time.monotonic() >= deadline:
                raise RuntimeError(f"The main {(app or _current).display} instance could not be closed.")
            time.sleep(0.5)
    return n


def default_slot_running() -> bool:
    return bool(default_slot_pids())


def launch_default_slot(exe: Path | None = None, *, codex_chat: str | None = None) -> None:
    """Launch the app on its default slot (no --user-data-dir)."""
    app = CODEX if codex_chat else _current
    exe = exe or (find_app_exe(app=app) if codex_chat else find_app_exe())
    if exe is None:
        raise RuntimeError(f"{app.display} not found. Is the desktop app installed?")
    args = [str(exe)]
    if app is CODEX:
        args.append("--force-renderer-accessibility")
    if codex_chat:
        args.append(f"codex://threads/{codex_chat}")
    subprocess.Popen(
        args,
        env=_codex_default_env() if app is CODEX else None,
        creationflags=DETACHED_FLAGS, close_fds=True,
        stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
    )


def _move_retry(src: Path, dst: Path, timeout: float = 15.0) -> None:
    """Rename with retries — file locks linger a few seconds after taskkill.
    Falls back to copy+delete when src and dst sit on different volumes."""
    if dst.exists():
        raise FileExistsError(f"Destination already exists: {dst}")
    deadline = time.monotonic() + timeout
    while True:
        try:
            os.rename(src, dst)
            return
        except PermissionError:
            if time.monotonic() >= deadline:
                raise
            time.sleep(0.5)
        except OSError as exc:
            if exc.errno == errno.EXDEV:
                shutil.move(str(src), str(dst))
                return
            raise


def _rmtree_retry(path: Path, timeout: float = 15.0) -> None:
    """Delete a tree, retrying while file handles from a just-killed process
    are still being released. Raises only if the tree survives the timeout."""
    deadline = time.monotonic() + timeout
    while True:
        try:
            _rmtree(path)
        except OSError:
            pass
        if not path.exists():
            return
        if time.monotonic() >= deadline:
            raise OSError(f"Could not remove {path} — files still in use.")
        time.sleep(0.5)


def stash_default_slot() -> bool:
    """Move the default slot aside before a fresh sign-in. False = nothing
    to stash (the user had no default-slot state). Refuses to clobber an
    existing backup — that would destroy a previously stashed main session."""
    slot, backup = default_slot_dir(), backup_dir()
    if backup is not None and backup.is_dir():
        raise RuntimeError("A stashed session already exists; refusing to overwrite it.")
    if slot is None:
        # No candidate layout holds a profile. Usually that just means the user
        # has never signed in to the default instance — safe, nothing to stash.
        # But if a candidate carries a relocation marker, the app has moved its
        # userData somewhere this tool does not know about, and the "fresh"
        # sign-in would land in the real profile instead. Refuse: a silent
        # mis-isolation is worse than a failed command.
        moved = relocated_slot_dirs()
        if moved:
            raise RuntimeError(
                "The app has relocated its user data and this tool cannot find the "
                "new location, so a sign-in would land in your existing profile. "
                "Relocated: " + "; ".join(str(p) for p in moved)
            )
        return False
    if any(candidate != slot and _is_live_userdata(candidate) for candidate in slot_candidates(_current)):
        raise RuntimeError("Multiple Claude data folders are in use. Cannot start a fresh sign-in safely.")
    _move_retry(slot, backup)
    return True


def restore_default_slot(*, during_signin: bool = False) -> None:
    """Bring the stashed main session back, discarding whatever the sign-in flow
    left in the default location. No-op when there is no stash. The caller MUST
    have killed the fresh instance first, or the slot's files stay locked. The
    backup is kept until the rename succeeds. Recovery after interruption
    preserves any alternate location whose origin is unknown."""
    backup = backup_dir()
    if backup is None or not backup.is_dir():
        return
    if not _is_live_userdata(backup):
        raise RuntimeError(f"Backup {backup} has no recognized profile data. Nothing was removed.")
    # Restore to where the stash was TAKEN FROM, by stripping the suffix —
    # not to whatever default_slot_dir() resolves now. After a cancelled
    # sign-in nothing is live, so probing would return None here; and this way
    # the restore is an exact inverse of the move that created the stash.
    slot = backup.with_name(backup.name[: -len(BACKUP_SUFFIX)])
    live = default_slot_dir()
    if live is not None and live != slot:
        if not during_signin:
            raise RuntimeError(f"Claude data also exists at {live}. Move it aside before restoring {backup}.")
        _rmtree_retry(live)  # The active sign-in may have created a new layout.
    if slot.is_dir():
        _rmtree_retry(slot)  # the throwaway fresh session; raises if still locked
    _move_retry(backup, slot)


def has_orphan_backup() -> bool:
    """A leftover stash means a previous sign-in flow was interrupted."""
    backup = backup_dir()
    return backup is not None and backup.is_dir()


def discard_backup() -> None:
    backup = backup_dir()
    if backup is not None and backup.is_dir():
        _rmtree(backup)


# A successful sign-in replaces only what identifies the account. Anything not listed here,
# including files added by future app versions, belongs to the user and stays in the profile.
_LOGIN_ENTRIES = frozenset({
    "Local State",  # holds the key that decrypts the cookies and tokens below
    "Network", "Cookies", "Cookies-journal", "Cookies-wal",
    "config.json",  # merged, see _merged_config
    "ant-did", "ant-device-registry.json",
})
# Web data of the signed-in account. Kept when the same account signs in again.
_ACCOUNT_WEB_ENTRIES = frozenset({
    "Local Storage", "Session Storage", "IndexedDB", "WebStorage", "Service Worker", "databases",
    "File System", "blob_storage", "shared_proto_db", "Shared Dictionary",
    "DIPS", "DIPS-wal", "DIPS-shm", "Cache", "Code Cache", "fcache", "plan-usage-history.json",
})
_ACCOUNT_CONFIG_KEYS = frozenset({
    "lastKnownAccountUuid", "lastActiveOrgUuid", "nonHardwareKey", "bootSideSessions", "sshTransportFlagLastAnswer",
})
_ADOPT_DIR = ".mi-adopt"
_ADOPT_JOURNAL = "journal.json"


def _read_config(folder: Path) -> dict | None:
    try:
        config = json.loads((folder / "config.json").read_text(encoding="utf-8-sig"))
    except (OSError, ValueError):
        return None
    return config if isinstance(config, dict) else None


def _has_encrypted_value(value: object) -> bool:
    """Chromium's v10/v11 prefix in base64: unreadable once Local State changes."""
    if isinstance(value, str):
        return value.startswith(("djEw", "djEx"))
    if isinstance(value, dict):
        return any(map(_has_encrypted_value, value.values()))
    return isinstance(value, list) and any(map(_has_encrypted_value, value))


def _merged_config(old: dict, fresh: dict) -> dict:
    """The profile's settings with the new login."""
    def account(key: str, value: object) -> bool:
        return key.startswith("oauth:") or key in _ACCOUNT_CONFIG_KEYS or _has_encrypted_value(value)

    merged = {key: value for key, value in old.items() if not account(key, value)}
    for key, value in fresh.items():
        if account(key, value) or key not in merged:
            merged[key] = value
    return merged


def _adoption_target(profile: Path) -> Path:
    target = claude_profile_userdata(profile)
    if target != profile and not target.resolve().is_relative_to(profile.resolve()):
        raise RuntimeError(f"Claude data of '{profile.name}' is outside its profile folder.")
    return target


def adopt_default_into(name: str) -> None:
    """Move the default slot's login into profile `name`, keeping the profile's
    settings, local sessions and other files. Any failure puts the profile back as
    it was; `recover_adoptions` does the same after a crash."""
    slot = default_slot_dir()
    if slot is None or not slot.is_dir():
        raise RuntimeError("No default-slot state to adopt.")
    profile = _profile_path(name)
    PROFILES_DIR.mkdir(parents=True, exist_ok=True)
    if not profile.exists():
        _move_retry(slot, profile)
        return

    _recover_profile(profile)
    target = _adoption_target(profile)
    # Inside the target, every swap below is a rename on one volume.
    staging = target / _ADOPT_DIR
    fresh, previous = staging / "fresh", staging / "previous"
    try:
        previous.mkdir(parents=True)
        _move_retry(slot, fresh)
        replaced = set(_LOGIN_ENTRIES)
        old_config, new_config = _read_config(target), _read_config(fresh)
        if new_config is None:
            raise RuntimeError("The new login has no readable config.json. Nothing was changed.")
        if old_config is not None:
            account = new_config.get("lastKnownAccountUuid")
            if not account or account != old_config.get("lastKnownAccountUuid"):
                replaced |= _ACCOUNT_WEB_ENTRIES
            _write_atomic(fresh / "config.json",
                          json.dumps(_merged_config(old_config, new_config), ensure_ascii=False, indent=2).encode("utf-8"))
        else:
            replaced |= _ACCOUNT_WEB_ENTRIES
        present = {entry.name for entry in target.iterdir()} - {_ADOPT_DIR}
        removed = sorted(present & replaced)
        installed = sorted(entry.name for entry in fresh.iterdir()
                           if entry.name in replaced or entry.name not in present)
        _write_atomic(staging / _ADOPT_JOURNAL,
                      json.dumps({"removed": removed, "installed": installed}).encode("utf-8"))
        for entry in removed:
            _move_retry(target / entry, previous / entry)
        for entry in installed:
            _move_retry(fresh / entry, target / entry)
        (staging / _ADOPT_JOURNAL).unlink()  # from here on, the new login is the one kept
    except BaseException:
        _recover_adoption(target)
        raise
    try:
        _rmtree_retry(staging)
    except OSError:
        pass  # the login is in place; the next recovery removes the leftovers


def _recover_adoption(target: Path) -> None:
    """Undo an unfinished login swap. Safe to repeat if it is itself interrupted."""
    staging = target / _ADOPT_DIR
    if not staging.is_dir():
        return
    journal = staging / _ADOPT_JOURNAL
    if journal.is_file():
        try:
            data = json.loads(journal.read_text(encoding="utf-8"))
            removed, installed = set(data["removed"]), set(data["installed"])
            if not all(isinstance(entry, str) and Path(entry).name == entry for entry in removed | installed):
                raise ValueError("invalid entry")
            for entry in sorted(removed | installed):
                current, saved = target / entry, staging / "previous" / entry
                if saved.exists():
                    _remove_entry(current)
                    _move_retry(saved, current)
                elif entry not in removed:
                    _remove_entry(current)
            journal.unlink()
        except (OSError, ValueError, KeyError, TypeError) as exc:
            raise RuntimeError(f"Could not restore '{target}'. Its previous login is kept in {staging}.") from exc
    _rmtree_retry(staging)


def _remove_entry(path: Path) -> None:
    if path.is_dir():
        _rmtree_retry(path)
    else:
        path.unlink(missing_ok=True)


def _recover_profile(profile: Path) -> None:
    # Mid-swap, neither location may look like live data, so check both.
    for target in (profile, _relocated_userdata(profile)):
        _recover_adoption(target)


def recover_adoptions() -> None:
    """Restore every profile whose login swap was interrupted. Needs claude_snapshot_lock."""
    for profile in list_profiles():
        _recover_profile(profile)


# --- Desktop shortcuts ---------------------------------------------------- #
_desktop_cache: Path | None = None


def desktop_dir() -> Path:
    import ctypes

    global _desktop_cache
    if _desktop_cache is not None:
        return _desktop_cache
    path = ctypes.create_unicode_buffer(260)
    desktop_directory = 0x0010  # CSIDL_DESKTOPDIRECTORY
    result = ctypes.windll.shell32.SHGetFolderPathW(None, desktop_directory, None, 0, path)
    _desktop_cache = Path(path.value) if result == 0 and path.value else Path.home() / "Desktop"
    return _desktop_cache


def pythonw_path() -> str:
    candidate = Path(sys.executable).with_name("pythonw.exe")
    return str(candidate) if candidate.exists() else sys.executable


def shortcut_filename(name: str) -> str:
    """Per-app shortcut filename, prefixed so Claude and Codex profiles don't collide."""
    return f"{_current.display} - {name}.lnk"


def _save_shortcut(lnk: Path, target: str, args: str, *,
                   icon: Path | str | None = None, replace: bool = False) -> Path:
    if not replace and os.path.lexists(lnk):
        raise FileExistsError(f"A desktop item named {lnk.name!r} already exists.")
    env = dict(
        os.environ,
        SC_LNK=str(lnk),
        SC_TARGET=target,
        SC_ARGS=args,
        SC_WORK=str(PROJECT_DIR),
        SC_ICON=str(icon) if icon else "",
    )
    script = (
        "$ErrorActionPreference='Stop';"
        "$w=New-Object -ComObject WScript.Shell;"
        "$s=$w.CreateShortcut($env:SC_LNK);"
        "$s.TargetPath=$env:SC_TARGET;"
        "$s.Arguments=$env:SC_ARGS;"
        "if ($env:SC_ICON) {$s.WorkingDirectory=$env:SC_WORK;$s.IconLocation=$env:SC_ICON};"
        "$s.Save()"
    )
    subprocess.run(
        ["powershell", "-NoProfile", "-Command", script],
        env=env, capture_output=True, text=True, creationflags=NO_WINDOW,
        check=True, timeout=20,
    )
    return lnk


def _notify_shortcut_rename(old_link: Path, new_link: Path) -> None:
    import ctypes

    # Send a rename event so Explorer can reuse the existing icon position.
    rename_item, path_w, flush_nowait = 0x00000001, 0x0005, 0x3000
    notify = ctypes.windll.shell32.SHChangeNotify
    notify.restype = None
    notify(rename_item, path_w | flush_nowait, ctypes.c_wchar_p(str(old_link)), ctypes.c_wchar_p(str(new_link)))


def create_shortcut(name: str, exe: Path | None = None) -> Path:
    _profile_path(name)
    lnk = desktop_dir() / shortcut_filename(name)
    target, args = _launcher_invocation(name)
    return _save_shortcut(lnk, target, args, icon=exe or find_app_exe() or target)


def manager_shortcut_path() -> Path:
    return desktop_dir() / "AI Multi-Instance.lnk"


def create_manager_shortcut() -> Path:
    target = sys.executable
    args = "" if getattr(sys, "frozen", False) else subprocess.list2cmdline([str(PROJECT_DIR / "main.py")])
    return _save_shortcut(manager_shortcut_path(), target, args, icon=target)


def shortcut_exists(name: str) -> bool:
    return (desktop_dir() / shortcut_filename(name)).exists()


def delete_shortcut(name: str) -> bool:
    lnk = desktop_dir() / shortcut_filename(name)
    try:
        lnk.unlink()
    except FileNotFoundError:
        return False
    return True
