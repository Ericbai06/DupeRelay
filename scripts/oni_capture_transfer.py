"""Bounded, single-SSH transfer of diagnostic files without tar extraction side effects."""
import math
import os
from pathlib import Path, PurePosixPath
import selectors
import shlex
import subprocess
import tarfile
import tempfile
import time

from .oni_target import SAFE_TARGET

MAX_FILES = 8192
MAX_FILE_BYTES = 64 * 1024 * 1024
MAX_ERRORS = 64
CHUNK = 64 * 1024


def _names(names):
    if not isinstance(names, list) or len(names) > MAX_FILES:
        raise ValueError("invalid or excessive file list")
    for name in names:
        if (not isinstance(name, str) or not name or any(c in name for c in "\x00\r\n\\")
                or len(name.encode("utf-8")) > 255):
            raise ValueError("invalid artifact name")
        path = PurePosixPath(name)
        if path.is_absolute() or ".." in path.parts or str(path) != name or name == ".":
            raise ValueError("artifact path escapes its directory")
    if len(set(names)) != len(names):
        raise ValueError("duplicate artifact names")
    return set(names)


def _error(result, message):
    if len(result["errors"]) < MAX_ERRORS:
        result["errors"].append(str(message)[:1024])
    elif len(result["errors"]) == MAX_ERRORS:
        result["errors"].append("additional transfer errors omitted")


def _destination_fd(destination):
    """Walk with no-follow directory descriptors, including existing ancestors."""
    path = Path(os.path.abspath(destination))
    fd = os.open("/", os.O_RDONLY | os.O_DIRECTORY)
    try:
        for part in path.parts[1:]:
            try:
                os.mkdir(part, dir_fd=fd)
            except FileExistsError:
                pass
            next_fd = os.open(part, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=fd)
            os.close(fd)
            fd = next_fd
        return fd
    except BaseException:
        os.close(fd)
        raise


def _write_member(stream, info, root_fd):
    """Never replace existing files, follow links, or leave a truncated new file."""
    fd = os.dup(root_fd)
    created = False
    leaf = PurePosixPath(info.name).name
    try:
        for part in PurePosixPath(info.name).parts[:-1]:
            try:
                os.mkdir(part, dir_fd=fd)
            except FileExistsError:
                pass
            child = os.open(part, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=fd)
            os.close(fd)
            fd = child
        output_fd = os.open(leaf, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o600, dir_fd=fd)
        created = True
        with os.fdopen(output_fd, "wb") as output:
            remaining = info.size
            while remaining:
                data = stream.read(min(CHUNK, remaining))
                if not data:
                    raise ValueError("truncated file payload")
                output.write(data)
                remaining -= len(data)
    except BaseException:
        if created:
            os.unlink(leaf, dir_fd=fd)
        raise
    finally:
        os.close(fd)


def _extract_archive(archive, names, destination, max_bytes):
    """Read plain ustar records; reject extended headers rather than allocating their payloads."""
    result = {"files": 0, "bytes": 0, "errors": []}
    requested = _names(names)
    seen, copied = set(), set()
    try:
        root_fd = _destination_fd(destination)
    except Exception as error:
        _error(result, f"destination: {error}")
        return result
    try:
        with Path(archive).open("rb") as stream:
            for index in range(MAX_FILES + 1):
                block = stream.read(512)
                if not block or block == b"\x00" * 512:
                    break
                if index >= MAX_FILES:
                    _error(result, "archive exceeds file count limit")
                    break
                try:
                    info = tarfile.TarInfo.frombuf(block, "utf-8", "strict")
                except (tarfile.HeaderError, UnicodeError) as error:
                    _error(result, f"invalid archive header: {error}")
                    break
                payload = stream.tell()
                if info.size < 0:
                    _error(result, "negative archive entry size")
                    break
                # Our -T list prefixes ./ to prevent tar treating names as options.
                name = info.name[2:] if info.name.startswith("./") else info.name
                info.name = name
                try:
                    _names([name])
                    if name not in requested or name in seen:
                        raise ValueError("unexpected or duplicate archive entry")
                    seen.add(name)
                    if not info.isreg() or info.type not in (tarfile.REGTYPE, tarfile.AREGTYPE):
                        raise ValueError("only regular files allowed; links/directories/extensions rejected")
                    if info.size > MAX_FILE_BYTES or result["bytes"] + info.size > max_bytes:
                        raise ValueError("file or total byte limit exceeded")
                    _write_member(stream, info, root_fd)
                    result["files"] += 1
                    result["bytes"] += info.size
                    copied.add(name)
                except Exception as error:
                    _error(result, f"{name}: {type(error).__name__}: {error}")
                stream.seek(payload + ((info.size + 511) // 512) * 512)
            missing = sorted(requested - copied)
            if missing:
                _error(result, f"{len(missing)} requested files not acquired; first: " + ", ".join(missing[:12]))
    except Exception as error:
        _error(result, f"archive: {type(error).__name__}: {error}")
    finally:
        os.close(root_fd)
    return result


def _spool(command, file_list, archive, timeout, limit):
    """Drain both pipes with a deadline; keep stdout on disk, stderr bounded."""
    errors, stderr = [], bytearray()
    total = 0
    deadline = time.monotonic() + timeout
    with open(file_list, "rb") as input_file, open(archive, "wb") as output:
        process = subprocess.Popen(command, stdin=input_file, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        try:
            with selectors.DefaultSelector() as selector:
                selector.register(process.stdout, selectors.EVENT_READ, "stdout")
                selector.register(process.stderr, selectors.EVENT_READ, "stderr")
                while selector.get_map():
                    remaining = deadline - time.monotonic()
                    if remaining <= 0:
                        raise TimeoutError("SSH tar transfer deadline exceeded")
                    for key, _ in selector.select(min(remaining, 0.25)):
                        data = os.read(key.fileobj.fileno(), CHUNK)
                        if not data:
                            selector.unregister(key.fileobj)
                        elif key.data == "stderr":
                            stderr.extend(data[:max(0, 16384 - len(stderr))])
                        else:
                            accepted = min(len(data), max(0, limit - total))
                            output.write(data[:accepted])
                            total += accepted
                            if accepted != len(data):
                                raise ValueError("SSH tar archive byte limit exceeded")
                code = process.wait(timeout=max(0.001, deadline - time.monotonic()))
                if code:
                    errors.append(f"SSH tar exited {code}: {stderr.decode('utf-8', errors='replace')[:2048]}")
        except Exception as error:
            errors.append(f"{type(error).__name__}: {error}")
        finally:
            if process.poll() is None:
                process.kill()
            process.wait()
            process.stdout.close()
            process.stderr.close()
    return errors


def fetch_remote_files(target, source_dir, names, destination, timeout, max_bytes):
    """Return files/bytes/errors, retaining validated earlier files after partial failure."""
    result = {"files": 0, "bytes": 0, "errors": []}
    try:
        _names(names)
        if (not isinstance(target, str) or SAFE_TARGET.fullmatch(target) is None
                or target.startswith("-") or len(target) > 255):
            raise ValueError("invalid SSH target")
        if (not isinstance(source_dir, str) or not source_dir.startswith("/")
                or any(c in source_dir for c in "\x00\r\n")):
            raise ValueError("source directory must be absolute")
        if not isinstance(max_bytes, int) or isinstance(max_bytes, bool) or max_bytes < 0:
            raise ValueError("invalid byte budget")
        if not isinstance(timeout, (float, int)) or not math.isfinite(timeout) or timeout <= 0:
            raise ValueError("invalid transfer timeout")
        if not names:
            return result
        command = ["ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10", target,
                   "COPYFILE_DISABLE=1 tar --format=ustar --null -C " + shlex.quote(source_dir) + " -cf - -T -"]
        with tempfile.TemporaryDirectory(prefix="oni-capture-transfer-") as temporary:
            file_list = Path(temporary) / "names"
            archive = Path(temporary) / "bundle.tar"
            file_list.write_text("".join("./" + name + "\x00" for name in names), encoding="utf-8")
            # One header + up to 511 padding bytes per file, and tar end blocks.
            transfer_errors = _spool(command, file_list, archive, float(timeout), max_bytes + len(names) * 1024 + 10240)
            result = _extract_archive(archive, names, destination, max_bytes)
            # Transport failure is causal; do not hide it behind dozens of
            # missing-file consequences when the bounded error list fills.
            result["errors"] = (transfer_errors + result["errors"])[:MAX_ERRORS]
    except Exception as error:
        _error(result, f"{type(error).__name__}: {error}")
    return result
