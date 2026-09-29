import io
from pathlib import Path
import sys
import tarfile
import time

import pytest
from . import oni_capture_transfer as transfer


def archive(path, entries):
    with tarfile.open(path, "w", format=tarfile.USTAR_FORMAT) as output:
        for name, content, kind in entries:
            info = tarfile.TarInfo(name)
            info.type = kind
            if kind in (tarfile.REGTYPE, tarfile.AREGTYPE):
                info.size = len(content)
            else:
                info.linkname = content.decode()
            output.addfile(info, io.BytesIO(content) if info.isreg() else None)
    return path


def test_regular_nested_and_no_overwrite(tmp_path):
    source = archive(tmp_path / "data.tar", [("./sub/a", b"abc", tarfile.REGTYPE), ("b", b"new", tarfile.REGTYPE)])
    dest = tmp_path / "out"
    dest.mkdir()
    (dest / "b").write_bytes(b"old")
    result = transfer._extract_archive(source, ["sub/a", "b"], dest, 99)
    assert result["files"] == 1 and result["bytes"] == 3
    assert (dest / "sub/a").read_bytes() == b"abc"
    assert (dest / "b").read_bytes() == b"old"
    assert result["errors"]


@pytest.mark.parametrize("kind", [tarfile.SYMTYPE, tarfile.LNKTYPE, tarfile.DIRTYPE, tarfile.XHDTYPE])
def test_links_directories_extensions_rejected(tmp_path, kind):
    source = archive(tmp_path / "data.tar", [("a", b"/outside", kind), ("b", b"yes", tarfile.REGTYPE)])
    result = transfer._extract_archive(source, ["a", "b"], tmp_path / "out", 99)
    assert result["files"] == 1
    assert not (tmp_path / "out/a").exists()
    assert (tmp_path / "out/b").read_bytes() == b"yes"


def test_escape_unexpected_duplicate_and_budget(tmp_path):
    source = archive(tmp_path / "data.tar", [("../escape", b"x", tarfile.REGTYPE),
        ("a", b"ok", tarfile.REGTYPE), ("a", b"bad", tarfile.REGTYPE),
        ("unknown", b"bad", tarfile.REGTYPE), ("b", b"large", tarfile.REGTYPE)])
    result = transfer._extract_archive(source, ["a", "b"], tmp_path / "out", 3)
    assert result["files"] == 1 and result["bytes"] == 2
    assert (tmp_path / "out/a").read_bytes() == b"ok"
    assert not (tmp_path / "escape").exists()
    assert not (tmp_path / "out/unknown").exists()
    assert not (tmp_path / "out/b").exists()


def test_destination_symlink_ancestor_rejected(tmp_path):
    source = archive(tmp_path / "data.tar", [("sub/a", b"no", tarfile.REGTYPE)])
    dest, outside = tmp_path / "out", tmp_path / "outside"
    outside.mkdir()
    dest.mkdir()
    (dest / "sub").symlink_to(outside, target_is_directory=True)
    result = transfer._extract_archive(source, ["sub/a"], dest, 99)
    assert result["files"] == 0 and result["errors"]
    assert not (outside / "a").exists()
    assert transfer._extract_archive(source, ["sub/a"], dest / "sub", 99)["files"] == 0


def test_truncated_transfer_preserves_complete_file(tmp_path):
    source = archive(tmp_path / "data.tar", [("a", b"good", tarfile.REGTYPE), ("b", b"123456789", tarfile.REGTYPE)])
    source.write_bytes(source.read_bytes()[:1539])
    result = transfer._extract_archive(source, ["a", "b"], tmp_path / "out", 99)
    assert result["files"] == 1
    assert (tmp_path / "out/a").read_bytes() == b"good"
    assert not (tmp_path / "out/b").exists()


@pytest.mark.parametrize("target,directory,names", [
    ("-oProxyCommand-bad", "/ok", ["a"]), ("mm;bad", "/ok", ["a"]),
    ("mm", "relative", ["a"]), ("mm", "/ok", ["../bad"]),
    ("mm", "/ok", ["a\nb"]), ("mm", "/ok", ["/bad"]),
    ("mm", "/ok", ["a", "a"]), ("mm", "/ok", ["."]),
])
def test_invalid_request_never_starts_process(tmp_path, monkeypatch, target, directory, names):
    monkeypatch.setattr(transfer.subprocess, "Popen", lambda *a, **k: pytest.fail("unexpected process"))
    result = transfer.fetch_remote_files(target, directory, names, tmp_path / "out", 1, 100)
    assert result["errors"] and result["files"] == 0


def test_single_tar_command_quoting_and_partial_errors(tmp_path, monkeypatch):
    calls = []
    def spool(command, names, output, timeout, limit):
        calls.append(command)
        assert "'\"'\"'" in command[-1]
        assert Path(names).read_text() == "./a space\x00./-leading\x00"
        archive(output, [("./a space", b"x", tarfile.REGTYPE), ("./-leading", b"y", tarfile.REGTYPE)])
        return ["simulated partial SSH failure"]
    monkeypatch.setattr(transfer, "_spool", spool)
    result = transfer.fetch_remote_files("mm", "/source ' quote; $(ignored)", ["a space", "-leading"], tmp_path / "out", 1, 100)
    assert len(calls) == 1 and calls[0][0] == "ssh"
    assert result["files"] == 2 and result["bytes"] == 2
    assert "simulated partial SSH failure" in result["errors"]


def test_spool_bounds_stdout_and_deadline(tmp_path):
    names, output = tmp_path / "names", tmp_path / "out"
    names.write_text("")
    errors = transfer._spool([sys.executable, "-c", "import sys;sys.stdout.buffer.write(b'x'*2000000)"], names, output, 5, 10000)
    assert output.stat().st_size == 10000 and errors
    before = time.monotonic()
    errors = transfer._spool([sys.executable, "-c", "import time;time.sleep(10)"], names, output, .15, 10000)
    assert time.monotonic() - before < 3 and errors


def test_file_count_bound(tmp_path, monkeypatch):
    monkeypatch.setattr(transfer, "MAX_FILES", 1)
    source = archive(tmp_path / "data.tar", [("unknown", b"x", tarfile.REGTYPE), ("a", b"x", tarfile.REGTYPE)])
    result = transfer._extract_archive(source, ["a"], tmp_path / "out", 100)
    assert result["files"] == 0
    assert any("file count limit" in error for error in result["errors"])


def test_system_tar_roundtrip_ustar_null_names(tmp_path):
    source = tmp_path / "source"
    source.mkdir()
    names = ["a space", "-leading", "trailing "]
    for name in names:
        (source / name).write_bytes(name.encode())
    listing, packed = tmp_path / "names", tmp_path / "packed"
    listing.write_bytes(b"".join(("./" + name).encode() + b"\x00" for name in names))
    errors = transfer._spool(["tar", "--format=ustar", "--null", "-C", str(source), "-cf", "-", "-T", "-"], listing, packed, 3, 65536)
    assert not errors
    result = transfer._extract_archive(packed, names, tmp_path / "out", 1000)
    assert not result["errors"] and result["files"] == 3
