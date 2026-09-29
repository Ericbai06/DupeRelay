"""Comparison of the live synchronization evidence surfaces.

This replaces the retired ``[SoakHash]`` / ``[IntegrationEvidence]`` log
scraping. Instead of matching text the mod may or may not print, it reads the
two typed control-plane queries that the two-machine acceptance run proved
actually work:

``query state_hash_seals``
    ``{"count": int, "canonicalGeneration": int|None, "seals":
    [{"tick": int, "canonicalGeneration": int, "lastExecutedSequence": int,
    "combined": hex, "contributors": {id: hex}, "observations": {id: hex}}]}``
    -- a ring of recent per-tick seals, produced by
    ``Multiplayer/GameBridge/Simulation/StateHashCollector.cs``. Tick numbers
    restart at 1 on every rehost, so seals are scoped to one canonical
    generation before anything is compared; see :func:`latest_generation_seals`.

``query replay``
    ``{"availability": str, "canonicalGeneration": int|None,
    "lastAppliedTick": int, "lastExecutedSequence": int, "stateHash": hex|None,
    "detail": str}``.

Everything here is a pure function over already-fetched payloads: no process is
launched and no game is driven, so it is unit-testable without hardware. The
transport that fetches the payloads lives in :mod:`scripts.oni_integration`.

Two rules carry the weight, and both exist because their absence produced false
verdicts before:

* **Compare sequence and state at the same simulation point.** Peers at the
  same generation, tick and phase must have executed the same command prefix.
  A different sequence there is an ordering failure, even when another tick
  agrees. A peer still on an earlier tick has no observation for the later
  point; that absence alone is not an ordering failure.
* **A verdict needs comparable ticks.** An empty overlap is not a pass. This is
  the ``queued is not PASS`` rule: absence of contradiction is not evidence of
  agreement.
"""

from typing import Any, Final, TypedDict

HEX: Final = "0123456789abcdefABCDEF"


class Seal(TypedDict):
    tick: int
    canonicalGeneration: int | None
    lastExecutedSequence: int
    phase: str | None
    combined: str
    contributors: dict[str, str]
    observations: dict[str, str]


class Verdict(TypedDict):
    passed: bool
    # Seals actually compared, and how many distinct ticks they cover. The
    # two differ: a generation's first tick contributes a pre/post pair, so
    # it is two comparisons at one tick. Reporting only ticks would understate
    # the work and hide the pair all over again.
    comparedSeals: int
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
        generation = item.get("canonicalGeneration")
        phase = item.get("phase")
        seals.append(Seal(
            tick=tick,
            canonicalGeneration=generation if _is_index(generation) else None,
            lastExecutedSequence=sequence,
            phase=phase if isinstance(phase, str) and phase else None,
            combined=str(item["combined"]).lower(),
            contributors=_digest_map(
                item.get("contributors", {}), f"{label}.contributors", failures),
            observations=_digest_map(
                item.get("observations", {}), f"{label}.observations", failures),
        ))
    seals = latest_generation_seals(seals)
    keys = [seal_key(seal) for seal in seals]
    if len(set(keys)) != len(keys):
        failures.append(
            "state_hash_seals repeats a seal key (generation, tick, phase) "
            "within one generation")
    if failures:
        raise ValueError("; ".join(failures))
    return sorted(seals, key=lambda seal: seal["tick"])


def seal_key(seal: Seal) -> tuple:
    """Pair the same simulation point, keeping pre/post phases distinct."""
    return (
        seal["canonicalGeneration"],
        seal["tick"],
        seal["phase"],
    )


def latest_generation_seals(seals: list[Seal]) -> list[Seal]:
    """Keep only the generation the capture ends in.

    Tick numbering restarts at 1 on every rehost, so a ring that spans a
    rehost holds two entries per tick number that describe unrelated worlds.
    Comparing across that boundary is how a host and peer that agree get
    reported as diverged.

    The explicit per-seal generation decides it where the build sends one.
    Older captures carry no generation, so the ring is cut at the last point
    the tick number steps backwards -- entries arrive in ring order, which is
    what makes that readable at all, and why this runs before the seals are
    sorted by tick.
    """
    generations = {
        seal["canonicalGeneration"] for seal in seals
        if seal["canonicalGeneration"] is not None
    }
    if generations:
        newest = max(generations)
        return [
            seal for seal in seals if seal["canonicalGeneration"] == newest
        ]
    start = 0
    for index in range(1, len(seals)):
        if seals[index]["tick"] < seals[index - 1]["tick"]:
            start = index
    return seals[start:]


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
    """Compare command prefixes and states at shared simulation points."""
    host = {seal_key(seal): seal for seal in parse_seal_payload(host_payload)}
    peer = {seal_key(seal): seal for seal in parse_seal_payload(peer_payload)}
    failures: list[str] = []
    shared = set(host) & set(peer)
    compared = len(shared)
    compared_ticks = len({key[1] for key in shared})
    # Overlapping tick numbers without a matching generation and phase.
    host_ticks = {key[1] for key in host}
    peer_ticks = {key[1] for key in peer}
    skipped = len(
        (host_ticks & peer_ticks) - {key[1] for key in shared})
    for key in sorted(shared, key=lambda item: (item[1], str(item[2]))):
        host_seal, peer_seal = host[key], peer[key]
        if host_seal["lastExecutedSequence"] != peer_seal["lastExecutedSequence"]:
            failures.append(
                f"generation {key[0]} tick {key[1]} phase {key[2]}: "
                "executed sequence differs "
                f"(host {host_seal['lastExecutedSequence']} "
                f"peer {peer_seal['lastExecutedSequence']})")
        if host_seal["combined"] != peer_seal["combined"]:
            failures.extend(
                _contributor_failures(key[1], host_seal, peer_seal))
    if compared < minimum_compared:
        failures.append(
            f"only {compared} seal(s) were comparable on the full key, need "
            f"{minimum_compared}; {skipped} overlapping tick(s) matched no "
            "key and no agreement can be claimed")
    return Verdict(passed=not failures, comparedSeals=compared,
                   comparedTicks=compared_ticks, skippedTicks=skipped,
                   failures=failures)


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
        return Verdict(passed=False, comparedSeals=0, comparedTicks=0,
                       skippedTicks=0, failures=failures)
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
    return Verdict(passed=not failures,
                   comparedSeals=0 if failures else 1,
                   comparedTicks=0 if failures else 1,
                   skippedTicks=0, failures=failures)
