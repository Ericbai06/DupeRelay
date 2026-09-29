"""Exercise evidence preservation on the failure paths the old soak discarded."""
import argparse
import json
from pathlib import Path
from unittest.mock import patch

import pytest

from scripts import oni_desync_capture as capture
from scripts import oni_live_soak as soak


def observation(value):
    return {"response": {"ok": True, "result": value}}


def round_data():
    result = {}
    for role in ("host", "client"):
        result[role] = {
            "session": observation({"state": "HostLive" if role == "host" else "ClientLive",
                                     "inSession": True, "isLive": True}),
            "replay": observation({"lastAppliedTick": 990, "lastExecutedSequence": 3,
                                    "canonicalGeneration": 1}),
            "state_hash_seals": observation({"count": 1, "seals": [{
                "tick": 990, "canonicalGeneration": 1, "lastExecutedSequence": 3,
                "phase": "PostExecution", "combined": "aa", "contributors": {"grid": "aa"},
                "observations": {}}]}),
        }
    return result


def test_terminal_session_still_records_and_compares_both_seals():
    raw = round_data()
    raw["client"]["session"] = observation({"state": "Idle", "isLive": False})
    client_seal = raw["client"]["state_hash_seals"]["response"]["result"]["seals"][0]
    client_seal["combined"] = "bb"
    client_seal["contributors"]["grid"] = "bb"
    state = soak.initial_state(30)
    with pytest.raises(ValueError) as error:
        soak.evaluate_round(state, raw, 1)
    assert "session is not active" in str(error.value)
    assert "grid" in str(error.value)
    assert len(state["seals"]["host"]) == len(state["seals"]["client"]) == 1


def test_missing_terminal_replay_does_not_discard_seal_evidence():
    raw = round_data()
    raw["client"]["replay"] = {"response": {"ok": False, "error": "unbound"}}
    state = soak.initial_state(30)
    with pytest.raises(ValueError, match="unbound"):
        soak.evaluate_round(state, raw, 1)
    assert len(state["seals"]["client"]) == 1


def test_fetch_keeps_other_frames_when_a_file_is_missing(tmp_path):
    source = tmp_path / "source"
    source.mkdir()
    (source / "manifest.json").write_text(json.dumps({"schemaVersion": 1, "runId": "test",
        "frames": [{"gridFile": "a-missing.bin.gz"}, {"gridFile": "b-good.bin.gz"}]}))
    (source / "b-good.bin.gz").write_bytes(b"preserve me")
    result = capture.fetch_bundle("local", str(source), tmp_path / "copied", "test")
    assert result["errors"]
    assert (tmp_path / "copied" / "b-good.bin.gz").read_bytes() == b"preserve me"
    assert (tmp_path / "copied" / "manifest.json").exists()


@pytest.mark.parametrize("name", ["../outside", "/etc/passwd", "a/../../x", "a\\b", "./x"])
def test_manifest_cannot_escape_capture_directory(tmp_path, name):
    source = tmp_path / "source"
    source.mkdir()
    (source / "manifest.json").write_text(json.dumps({"schemaVersion": 1, "runId": "test",
        "frames": [{"gridFile": name}]}))
    with pytest.raises(ValueError):
        capture.fetch_bundle("local", str(source), tmp_path / "copied", "test")


def test_local_symlink_cannot_read_other_files(tmp_path):
    source = tmp_path / "source"
    source.mkdir()
    (tmp_path / "private").write_bytes(b"not evidence")
    (source / "grid.bin.gz").symlink_to(tmp_path / "private")
    (source / "manifest.json").write_text(json.dumps({"schemaVersion": 1, "runId": "test",
        "frames": [{"gridFile": "grid.bin.gz"}]}))
    result = capture.fetch_bundle("local", str(source), tmp_path / "copied", "test")
    assert "symlink" in result["errors"][0]
    assert not (tmp_path / "copied" / "grid.bin.gz").exists()


def test_file_and_bundle_read_limits(tmp_path):
    source = tmp_path / "file"
    source.write_bytes(b"12345")
    with pytest.raises(ValueError, match="exceeds"):
        capture.read_file("local", str(source), 4, 1)
    with pytest.raises(ValueError, match="exhausted"):
        capture.read_file("local", str(source), -1, 1)


def test_remote_resume_keeps_successful_files_and_prioritizes_recent_frames(tmp_path):
    manifest = json.dumps({"schemaVersion": 1, "runId": "test", "frames": [
        {"gridFile": "grid-00000001.bin.gz"}, {"gridFile": "grid-00000002.bin.gz"}]}).encode()
    calls = []
    def transfer(target, source, names, destination, timeout, limit):
        calls.append(names)
        name = names[0]
        (destination / name).write_bytes(b"complete")
        return {"files": 1, "bytes": 8, "errors": ["timeout"] if len(names) > 1 else []}
    with patch.object(capture, "read_file", return_value=manifest), \
         patch('scripts.oni_capture_transfer.fetch_remote_files', side_effect=transfer):
        result = capture.fetch_bundle("mm", "/capture", tmp_path / "out", "test")
    assert calls == [["grid-00000002.bin.gz", "grid-00000001.bin.gz"], ["grid-00000001.bin.gz"]]
    assert result["files"] == 3
    assert not result["errors"]
    assert result["transferWarnings"] == ["timeout"]


def test_collect_attempts_both_peers_and_never_freezes_foreign_run(tmp_path):
    calls = []
    def fake(target, op, args, timeout):
        calls.append((target, op))
        if target == "host":
            return {"runId": "foreign"}
        if op == "query.desync_capture":
            return {"runId": "test", "frozen": True, "directory": "/missing"}
        raise AssertionError("must not freeze foreign or already frozen captures")
    with patch.object(capture, "call", side_effect=fake):
        result = capture.collect({"host": "host", "client": "client"}, tmp_path / "out", "test", .1)
    assert not result["complete"]
    assert ("host", "query.desync_capture") in calls
    assert ("client", "query.desync_capture") in calls
    assert all(op == "query.desync_capture" for _, op in calls)
    assert (tmp_path / "out" / "collection.json").exists()


def test_partial_arm_freezes_successful_peer():
    calls = []
    def fake(target, op, args, timeout):
        calls.append((target, args["operation"]))
        if target == "client":
            raise RuntimeError("recorder unavailable")
        return {"runId": "test", "enabled": True}
    with patch.object(capture, "call", side_effect=fake):
        with pytest.raises(RuntimeError, match="unavailable"):
            capture.arm({"host": "host", "client": "client"}, "test")
    assert ("host", "freeze") in calls


def test_client_freezes_before_authority_to_preserve_its_failure_tick(tmp_path):
    calls = []
    def fake(target, operation, args, timeout):
        calls.append((target, operation))
        return {"runId": "test", "frozen": operation.startswith("action."), "directory": "/unavailable"}
    with patch.object(capture, "call", side_effect=fake), \
         patch.object(capture, "fetch_bundle", side_effect=RuntimeError("fixture stops before transfer")):
        result = capture.collect({"host": "host", "client": "client"}, tmp_path / "out", "test")
    assert calls.index(("client", "action.diagnostics.desync_capture")) < calls.index(("host", "query.desync_capture"))
    assert not result["complete"]


def test_soak_finally_collects_even_when_first_query_round_fails(tmp_path):
    args = soak.parser().parse_args(["--host", "local", "--client", "mm",
        "--duration-seconds", "1", "--output-dir", str(tmp_path / "soak")])
    assert args.diagnostics == "full"
    with patch.object(capture, "arm", return_value={}), \
         patch.object(soak, "collect_round", side_effect=RuntimeError("network down")), \
         patch.object(capture, "collect", return_value={"complete": False, "report": None}) as collect:
        result = soak.run(args)
    collect.assert_called_once()
    assert not result["passed"]
    assert any("network down" in error for error in result["failures"])
    assert any("coverage" in error for error in result["failures"])
    assert (tmp_path / "soak" / "verdict.json").exists()


def test_attach_preserves_capture_that_already_froze_on_desync(tmp_path):
    args = soak.parser().parse_args(["--host", "local", "--client", "mm",
        "--diagnostic-run-id", "test", "--output-dir", str(tmp_path / "soak")])
    def frozen(target, operation, parameters, timeout):
        assert operation == "query.desync_capture"
        return {"runId": "test", "frozen": True, "enabled": False, "reason": "desync tick=630"}
    with patch.object(capture, "call", side_effect=frozen), \
         patch.object(soak, "collect_round") as sample, \
         patch.object(capture, "collect", return_value={"complete": False,
             "report": {"status": "observed_divergence"}}) as collect:
        result = soak.run(args)
    sample.assert_not_called()
    collect.assert_called_once()
    assert not result["passed"]
    assert any("desync tick=630" in error for error in result["failures"])
    assert result["diagnostics"]["report"]["status"] == "observed_divergence"


def test_collect_recovers_exact_frozen_files_after_process_exit(tmp_path):
    from scripts.test_oni_desync_report import peer
    source_host = peer(tmp_path / "source-host", frozen=True)
    source_client = peer(tmp_path / "source-client", frozen=True)
    cached = {role: {"runId": "shared", "directory": str(path)} for role, path in
              (("host", source_host), ("client", source_client))}
    real_read, real_fetch = capture.read_file, capture.fetch_bundle
    with patch.object(capture, "call", side_effect=RuntimeError("game not running")), \
         patch.object(capture, "read_file", side_effect=lambda target, path, limit, timeout:
                      real_read("local", path, limit, timeout)), \
         patch.object(capture, "fetch_bundle", side_effect=lambda target, path, dest, identifier, timeout:
                      real_fetch("local", path, dest, identifier, timeout)):
        result = capture.collect({"host": "one", "client": "two"}, tmp_path / "out", "shared",
                                 known_statuses=cached)
    assert result["complete"]
    assert result["report"]["comparedFrames"] == 1
    status = json.loads((tmp_path / "out" / "capture-status.json").read_text())
    assert all(peer["recoveredFromDisk"] for peer in status["targets"].values())
