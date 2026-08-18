"""Comparison of the live synchronization evidence surfaces.

This replaces the retired ``[SoakHash]`` / ``[IntegrationEvidence]`` log
scraping. Instead of matching text the mod may or may not print, it reads the
two typed control-plane queries that the two-machine acceptance run proved
actually work:

``query state_hash_seals``
    ``{"count": int, "seals": [{"tick": int, "lastExecutedSequence": int,
    "combined": hex, "contributors": {id: hex}, "observations": {id: hex}}]}``
    -- a ring of recent per-tick seals, produced by
    ``Multiplayer/GameBridge/Simulation/StateHashCollector.cs``.

``query replay``
    ``{"availability": str, "canonicalGeneration": int|None,
    "lastAppliedTick": int, "lastExecutedSequence": int, "stateHash": hex|None,
    "detail": str}``.

Everything here is a pure function over already-fetched payloads: no process is
launched and no game is driven, so it is unit-testable without hardware. The
transport that fetches the payloads lives in :mod:`scripts.oni_integration`.

Two rules carry the weight, and both exist because their absence produced false
verdicts before:

* **Compare only at equal ``lastExecutedSequence``.** Two peers at the same tick
  that have executed a different number of commands are *supposed* to hold
  different state. Treating that as divergence reports lag as desync; treating a
  matching tick alone as agreement lets a peer that has executed nothing at all
  look synchronized. Such ticks are "not comparable", counted separately, and
  never scored either way.
* **A verdict needs comparable ticks.** An empty overlap is not a pass. This is
  the ``queued is not PASS`` rule: absence of contradiction is not evidence of
  agreement.
"""

from typing import Any, Final, TypedDict

HEX: Final = "0123456789abcdefABCDEF"


class Seal(TypedDict):
    tick: int
    lastExecutedSequence: int
    combined: str
    contributors: dict[str, str]
    observations: dict[str, str]


class Verdict(TypedDict):
    passed: bool
    comparedTicks: int
    skippedTicks: int
    failures: list[str]


def _is_hex(value: object) -> bool:
    return (isinstance(value, str) and bool(value)
            and all(character in HEX for character in value))


def _is_index(value: object) -> bool:
    return isinstance(value, int) and not isinstance(value, bool) and value >= 0


def _digest_map(value: object, label: str, failures: list[str]) -> dict[str, str]:
    if not isinstance(value, dict):
        failures.append(f"{label} must be an object")
        return {}
    result: dict[str, str] = {}
    for key, digest in value.items():
        if not isinstance(key, str) or not key:
            failures.append(f"{label} has an invalid contributor id")
            continue
        if not _is_hex(digest):
            failures.append(f"{label}.{key} is not a hex digest")
            continue
        result[key] = digest.lower()
    return result


def parse_seal_payload(payload: Any) -> list[Seal]:
    """Validate one ``query state_hash_seals`` response into ordered seals.

    Raises ``ValueError`` with every problem named at once, rather than failing
    on the first, so a malformed capture is diagnosed in a single pass.
    """
    failures: list[str] = []
    if not isinstance(payload, dict):
        raise ValueError("state_hash_seals payload must be an object")
    raw = payload.get("seals")
    if not isinstance(raw, list):
        raise ValueError("state_hash_seals payload lacks a seals array")
    count = payload.get("count")
    if count is not None and count != len(raw):
        failures.append(
            f"count {count!r} disagrees with {len(raw)} seals")
    seals: list[Seal] = []
    for index, item in enumerate(raw):
        label = f"seal[{index}]"
        if not isinstance(item, dict):
            failures.append(f"{label} must be an object")
            continue
        tick, sequence = item.get("tick"), item.get("lastExecutedSequence")
        if not _is_index(tick):
            failures.append(f"{label}.tick must be a non-negative integer")
            continue
        if not _is_index(sequence):
            failures.append(
                f"{label}.lastExecutedSequence must be a non-negative integer")
            continue
        if not _is_hex(item.get("combined")):
            failures.append(f"{label}.combined is not a hex digest")
            continue
        seals.append(Seal(
            tick=tick,
            lastExecutedSequence=sequence,
            combined=str(item["combined"]).lower(),
            contributors=_digest_map(
                item.get("contributors", {}), f"{label}.contributors", failures),
            observations=_digest_map(
                item.get("observations", {}), f"{label}.observations", failures),
        ))
    ticks = [seal["tick"] for seal in seals]
    if len(set(ticks)) != len(ticks):
        failures.append("state_hash_seals repeats a tick")
    if failures:
        raise ValueError("; ".join(failures))
    return sorted(seals, key=lambda seal: seal["tick"])


def _contributor_failures(tick: int, host: Seal, peer: Seal) -> list[str]:
    """Name which contributors moved, not merely that the digests differ."""
    failures: list[str] = []
    for label in ("contributors", "observations"):
        host_map, peer_map = host[label], peer[label]
        for key in sorted(set(host_map) | set(peer_map)):
            host_digest, peer_digest = host_map.get(key), peer_map.get(key)
            if host_digest is None:
                failures.append(
                    f"tick {tick}: {label} {key} is absent on the host")
            elif peer_digest is None:
                failures.append(
                    f"tick {tick}: {label} {key} is absent on the peer")
            elif host_digest != peer_digest:
                failures.append(
                    f"tick {tick}: {label} {key} differs "
                    f"(host {host_digest} peer {peer_digest})")
    if not failures:
        failures.append(
            f"tick {tick}: combined digest differs "
            f"(host {host['combined']} peer {peer['combined']}) "
            "but every reported contributor matches")
    return failures


def compare_seals(
    host_payload: Any,
    peer_payload: Any,
    minimum_compared: int = 1,
) -> Verdict:
    """Compare two seal captures tick by tick at equal executed sequence."""
    host = {seal["tick"]: seal for seal in parse_seal_payload(host_payload)}
    peer = {seal["tick"]: seal for seal in parse_seal_payload(peer_payload)}
    failures: list[str] = []
    compared = skipped = 0
    for tick in sorted(set(host) & set(peer)):
        host_seal, peer_seal = host[tick], peer[tick]
        if (host_seal["lastExecutedSequence"]
                != peer_seal["lastExecutedSequence"]):
            # Not a divergence: the peers have executed a different number of
            # commands, so they are entitled to hold different state here.
            skipped += 1
            continue
        compared += 1
        if host_seal["combined"] != peer_seal["combined"]:
            failures.extend(_contributor_failures(tick, host_seal, peer_seal))
    if compared < minimum_compared:
        failures.append(
            f"only {compared} tick(s) were comparable at an equal executed "
            f"sequence, need {minimum_compared}; {skipped} overlapping tick(s) "
            "were skipped and no agreement can be claimed")
    return Verdict(passed=not failures, comparedTicks=compared,
                   skippedTicks=skipped, failures=failures)


def compare_replay_lockstep(host_replay: Any, peer_replay: Any) -> Verdict:
    """Check that two ``query replay`` snapshots stand at the same frontier."""
    failures: list[str] = []
    for label, payload in (("host", host_replay), ("peer", peer_replay)):
        if not isinstance(payload, dict):
            failures.append(f"{label} replay payload must be an object")
            continue
        if not _is_index(payload.get("lastExecutedSequence")):
            failures.append(
                f"{label} replay lacks a non-negative lastExecutedSequence")
        if not _is_index(payload.get("lastAppliedTick")):
            failures.append(
                f"{label} replay lacks a non-negative lastAppliedTick")
    if failures:
        return Verdict(passed=False, comparedTicks=0, skippedTicks=0,
                       failures=failures)
    host_sequence = host_replay["lastExecutedSequence"]
    peer_sequence = peer_replay["lastExecutedSequence"]
    if host_sequence != peer_sequence:
        failures.append(
            f"executed sequence differs: host {host_sequence} "
            f"peer {peer_sequence}")
    elif host_sequence == 0:
        # Both peers idle at zero is the shape a run that never executed
        # anything takes. It is not lockstep, it is no evidence at all.
        failures.append(
            "both peers stand at executed sequence 0: nothing was executed, "
            "so lockstep is not demonstrated")
    host_hash, peer_hash = host_replay.get("stateHash"), peer_replay.get("stateHash")
    if host_hash is not None and peer_hash is not None and host_hash != peer_hash:
        failures.append(
            f"replay state hash differs at an equal executed sequence: "
            f"host {host_hash} peer {peer_hash}")
    return Verdict(passed=not failures, comparedTicks=0 if failures else 1,
                   skippedTicks=0, failures=failures)
