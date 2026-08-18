"""The catalog of two-machine scenario names.

This is what survived ``oni_scenario_contracts``. That module mixed a scenario
name catalog with two log-scraping verdict parsers, and both parsers outlived
their producers:

* ``[IntegrationEvidence] `` was emitted only by
  ``ONI_Together/DebugTools/TypedEvidenceLogCodec.cs``, which was never in the
  compile graph -- ``ProductionSourceBoundary.props`` never listed it -- so the
  running mod never printed a single line in that format. It was deleted in
  850551e.
* ``[SoakHash]`` was emitted by ``ONI_Together/DebugTools/SoakStateHash.cs`` and
  the ``SoakStateHashProbe.*`` family, which *did* run, and which 850551e also
  deleted. Its replacement is the typed ``query state_hash_seals`` surface
  backed by ``Multiplayer/GameBridge/Simulation/StateHashCollector.cs``.

Both parsers were therefore removed rather than carried forward. The live
per-tick comparison lives in :mod:`scripts.oni_state_hash_evidence`, which reads
the typed control-plane queries instead of scraping log text.

The scenario names themselves are still real: each one names an execution spec
in :mod:`scripts.oni_scenario_execution_specs` that drives actual debug commands
over the agent bridge.
"""

from typing import Final

SCENARIOS: Final[tuple[str, ...]] = (
    "remote-dig", "building-lifecycle", "research", "priority", "schedule",
    "building-config", "door", "uproot", "toggle", "inventory", "storage",
    "pickup", "deconstruct", "effect", "chat", "cursor", "animation",
    "motion", "entity-lifecycle", "dlc-runtime", "rocket",
)
