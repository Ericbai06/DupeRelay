import hashlib
from pathlib import Path, PureWindowsPath
import re
import subprocess
import time

from scripts.oni_target_contracts import (
    SCENARIO_EXECUTION_SPECS,
    build_evidence_bundle,
    resolve_enabled_mod,
    resolve_loaded_mod_dll,
    validate_execution_specs,
    validate_multiplayer_preflight,
    validate_target_selector,
    write_evidence_bundle_atomic,
)
from .oni_execution_receipts import parse_execution_receipts
from .oni_coverage_gate import canonical_coverage_digest, validate_execution_coverage


PERSISTENT_REL = "Library/Application Support/unity.Klei.Oxygen Not Included"
LOG_REL = "Library/Logs/Klei/Oxygen Not Included/Player.log"
GAME_STEAM_URL = "steam://rungameid/457140"
MCP_DLL_REL = f"{PERSISTENT_REL}/mods/Local/OniMcp/OniMcp.dll"
MODS_REL = f"{PERSISTENT_REL}/mods/mods.json"
SAFE_TARGET = re.compile(r"^[A-Za-z0-9_.@-]+$")
POLL_INTERVAL = 0.25


class Target:
    def __init__(self, name):
        if name != "local" and SAFE_TARGET.fullmatch(name) is None:
            raise ValueError(f"Unsafe SSH target: {name}")
        self.name = name

    def _remote(self, command, input_text=None):
        result = subprocess.run(
            ["ssh", "-o", "BatchMode=yes", self.name, command],
            input=None if input_text is None else input_text.encode("utf-8"),
            capture_output=True,
        )
        stdout = result.stdout.decode("utf-8", errors="replace")
        stderr = result.stderr.decode("utf-8", errors="replace")
        if result.returncode:
            raise RuntimeError(stderr.strip() or stdout.strip() or command)
        return stdout

    @staticmethod
    def _validate_rel(relative):
        if relative.startswith("/") or ".." in Path(relative).parts:
            raise ValueError(f"Path must be home-relative: {relative}")
        return relative.replace('"', '\\"').replace("`", "")

    def _local_path(self, relative):
        return Path.home() / self._validate_rel(relative)

    def size(self, relative):
        if self.name == "local":
            return self._local_path(relative).stat().st_size
        path = self._validate_rel(relative)
        return int(self._remote(f'stat -f %z "$HOME/{path}"').strip())

    def read(self, relative, offset=0):
        if self.name == "local":
            with self._local_path(relative).open("rb") as stream:
                stream.seek(offset)
                return stream.read().decode("utf-8", errors="replace")
        path = self._validate_rel(relative)
        return self._remote(f'tail -c +{offset + 1} "$HOME/{path}"')

    def sha256(self, relative):
        if self.name == "local":
            data = self._local_path(relative).read_bytes()
            return hashlib.sha256(data).hexdigest()
        path = self._validate_rel(relative)
        return self._remote(f'shasum -a 256 "$HOME/{path}"').split()[0]

    def game_running(self):
        if self.name == "local":
            result = subprocess.run(
                ["pgrep", "-x", "Oxygen Not Included"], capture_output=True)
            return result.returncode == 0
        result = subprocess.run([
            "ssh", "-o", "BatchMode=yes", self.name,
            "pgrep -x 'Oxygen Not Included'",
        ], capture_output=True)
        return result.returncode == 0

    def quit_game(self, timeout=120):
        if self.name == "local":
            subprocess.run([
                "osascript", "-e", 'tell application "Oxygen Not Included" to quit'
            ], check=False, capture_output=True)
        else:
            self._remote(
                "osascript -e 'tell application \"Oxygen Not Included\" to quit'")
        self._wait_for_game_state(False, timeout)

    def restart_game(self, timeout=120):
        if self.name == "local":
            subprocess.run([
                "osascript", "-e", 'tell application "Oxygen Not Included" to quit'
            ], check=False, capture_output=True)
        else:
            self._remote(
                "osascript -e 'tell application \"Oxygen Not Included\" to quit'")
        self._wait_for_game_state(False, timeout)
        self._open_game()
        # A wedged Steam client swallows steam:// URLs without a trace (seen
        # after a disk-full episode: `open` succeeds, content_log records no
        # App Running, the game never starts). One Steam restart clears it,
        # so spend half the budget waiting, then recycle Steam and try again
        # rather than burning the whole timeout on a launch that cannot land.
        if self._try_wait_for_game_state(True, timeout / 2):
            return
        self._restart_steam()
        self._open_game()
        self._wait_for_game_state(True, timeout / 2)

    def _open_game(self):
        if self.name == "local":
            subprocess.run(["open", GAME_STEAM_URL], check=True)
        else:
            self._remote(f'open "{GAME_STEAM_URL}"')

    def _restart_steam(self):
        quit_steam = (
            "osascript -e 'quit app \"Steam\"' >/dev/null 2>&1; sleep 5; "
            "pgrep -x steam_osx >/dev/null && { pkill -x steam_osx; sleep 3; }; "
            "open -a Steam; sleep 25"
        )
        if self.name == "local":
            subprocess.run(["bash", "-c", quit_steam], check=False)
        else:
            self._remote(quit_steam)

    def _try_wait_for_game_state(self, running, timeout):
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            if self.game_running() == running:
                return True
            time.sleep(POLL_INTERVAL)
        return False

    def _wait_for_game_state(self, running, timeout):
        if self._try_wait_for_game_state(running, timeout):
            return
        state = "start" if running else "quit"
        raise RuntimeError(f"{self.name}: ONI did not {state} within {timeout}s")

class MacTargetAdapter:
    def __init__(self, name):
        if name != "local" and SAFE_TARGET.fullmatch(name) is None:
            raise ValueError(f"Unsafe SSH target: {name}")
        self.name = name

    def _run(self, command):
        result = subprocess.run(command, capture_output=True)
        if result.returncode:
            raise RuntimeError(result.stderr.decode(errors="replace").strip())
        return result.stdout

    @staticmethod
    def _quoted(path):
        return "'" + str(path).replace("'", "'\"'\"'") + "'"

    def read_text(self, path, offset=0):
        if self.name == "local":
            with Path(path).open("rb") as stream:
                stream.seek(offset)
                return stream.read().decode("utf-8", errors="replace")
        remote = f"tail -c +{offset + 1} -- {self._quoted(path)}"
        return self._run(["ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10",
                          self.name, remote]).decode(
            "utf-8", errors="replace")

    def size(self, path):
        if self.name == "local":
            return Path(path).stat().st_size
        remote = f"stat -f %z -- {self._quoted(path)}"
        return int(self._run(["ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10",
                              self.name, remote]).strip())

    def sha256(self, path):
        if self.name == "local":
            return hashlib.sha256(Path(path).read_bytes()).hexdigest()
        remote = f"shasum -a 256 -- {self._quoted(path)}"
        digest = self._run(["ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10",
                            self.name, remote]).split()[0]
        return digest.decode().lower()

    def exists(self, path):
        if self.name == "local":
            return Path(path).is_file()
        remote = f"test -f {self._quoted(path)}"
        return subprocess.run(
            ["ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10",
             self.name, remote], capture_output=True
        ).returncode == 0

    def game_data_root(self):
        if self.name == "local":
            return Path.home() / PERSISTENT_REL
        home = self._run([
            "ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10",
            self.name, "printf %s \"$HOME\"",
        ]).decode()
        return Path(home) / PERSISTENT_REL

    def player_log_path(self):
        if self.name == "local":
            return Path.home() / LOG_REL
        home = self._run([
            "ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10",
            self.name, "printf %s \"$HOME\"",
        ]).decode()
        return Path(home) / LOG_REL

    def game_running(self):
        if self.name == "local":
            return subprocess.run(
                ["pgrep", "-x", "Oxygen Not Included"], capture_output=True,
            ).returncode == 0
        result = subprocess.run([
            "ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10",
            self.name, "pgrep -x 'Oxygen Not Included'",
        ], capture_output=True)
        return result.returncode == 0

    def quit_game(self, timeout=120):
        Target(self.name).quit_game(timeout)

    def restart_game(self, timeout=120):
        Target(self.name).restart_game(timeout)


class WindowsTargetAdapter:
    def __init__(self, name):
        if SAFE_TARGET.fullmatch(name) is None:
            raise ValueError(f"Unsafe SSH target: {name}")
        self.name = name

    def _powershell(self, script):
        import base64
        encoded = base64.b64encode(script.encode("utf-16-le")).decode("ascii")
        result = subprocess.run([
            "ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10",
            self.name, "powershell.exe",
            "-NoProfile", "-NonInteractive", "-EncodedCommand", encoded,
        ], capture_output=True)
        if result.returncode:
            raise RuntimeError(result.stderr.decode(errors="replace").strip())
        return result.stdout.decode("utf-8", errors="replace")

    @staticmethod
    def _literal(path):
        return str(path).replace("'", "''")

    def read_text(self, path, offset=0):
        script = (f"$b=[IO.File]::ReadAllBytes('{self._literal(path)}');"
                  f"[Console]::OpenStandardOutput().Write($b,{offset},$b.Length-{offset})")
        return self._powershell(script)

    def size(self, path):
        return int(self._powershell(
            f"(Get-Item -LiteralPath '{self._literal(path)}').Length").strip())

    def sha256(self, path):
        script = f"(Get-FileHash -Algorithm SHA256 -LiteralPath '{self._literal(path)}').Hash"
        digest = self._powershell(script).strip().lower()
        if re.fullmatch(r"[0-9a-f]{64}", digest) is None:
            raise ValueError("PowerShell returned an invalid SHA-256 digest")
        return digest

    def exists(self, path):
        return self._powershell(
            f"if (Test-Path -LiteralPath '{self._literal(path)}' -PathType Leaf) {{'1'}} else {{'0'}}"
        ).strip() == "1"

    def game_data_root(self):
        home = self._powershell("$env:USERPROFILE").strip()
        return PureWindowsPath(home) / "AppData/LocalLow/Klei/Oxygen Not Included"

    def player_log_path(self):
        return self.game_data_root() / "Player.log"

    def game_running(self):
        script = "if (Get-Process OxygenNotIncluded -ErrorAction SilentlyContinue) {'1'} else {'0'}"
        return self._powershell(script).strip() == "1"

    def quit_game(self, timeout=120):
        self._powershell(
            "Get-Process OxygenNotIncluded -ErrorAction SilentlyContinue | "
            "Stop-Process -Force")
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            if not self.game_running():
                return
            time.sleep(POLL_INTERVAL)
        raise RuntimeError(f"{self.name}: ONI did not quit within {timeout}s")

    def restart_game(self, timeout=120):
        self._powershell(
            "Get-Process OxygenNotIncluded -ErrorAction SilentlyContinue | Stop-Process -Force;"
            "Start-Process 'steam://run/457140'")
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            if self.game_running():
                return
            time.sleep(POLL_INTERVAL)
        raise RuntimeError(f"{self.name}: ONI did not start within {timeout}s")


def create_target_adapter(platform, name):
    if platform == "macos":
        return MacTargetAdapter(name)
    if platform == "windows":
        return WindowsTargetAdapter(name)
    raise ValueError(f"unsupported target platform: {platform}")


def resolve_adapter_artifacts(adapter):
    root = adapter.game_data_root()
    mods_root = root / "mods"
    mods_data = __import__("json").loads(
        adapter.read_text(root / "mods" / "mods.json"))
    player_log = adapter.read_text(adapter.player_log_path())
    dll_path = resolve_loaded_mod_dll(
        mods_data, player_log, mods_root, exists=adapter.exists)
    pdb_path = dll_path.with_suffix(".pdb")
    if not adapter.exists(pdb_path):
        raise FileNotFoundError(
            f"loaded ONI Together portable PDB is missing: {pdb_path}")
    return {
        "dllPath": str(dll_path),
        "dllHash": "sha256:" + adapter.sha256(dll_path),
        "pdbPath": str(pdb_path),
        "pdbHash": "sha256:" + adapter.sha256(pdb_path),
        "modsData": mods_data,
        "playerLogPath": str(adapter.player_log_path()),
    }
