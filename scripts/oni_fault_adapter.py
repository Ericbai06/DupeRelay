from __future__ import annotations

from typing import Protocol, final

from scripts.oni_fault_execution_specs import (
    FaultExecutionSpec,
    FaultOracle,
    FaultReceipt,
    FaultSetup,
    FaultSnapshot,
)


class FaultCommandRuntime(Protocol):
    def run_fault_command(self, command: str, target_id: str) -> None: ...
    def wait_for_fault_receipt(
        self, predicate: str, target_id: str, timeout: int
    ) -> FaultReceipt: ...


class FaultLifecycleBackend(Protocol):
    def setup_fault_case(self, spec: FaultExecutionSpec) -> FaultSetup: ...
    def capture_fault_invariant(
        self, spec: FaultExecutionSpec, target_id: str, phase: str
    ) -> FaultSnapshot: ...
    def evaluate_fault_oracle(
        self, spec: FaultExecutionSpec, receipt: FaultReceipt,
        setup: FaultSetup, snapshot: FaultSnapshot, phase: str,
    ) -> FaultOracle: ...
    def reset_fault_case(self, spec: FaultExecutionSpec, target_id: str) -> None: ...
    def cleanup_fault_case(self, spec: FaultExecutionSpec, target_id: str) -> None: ...


@final
class AdapterBackedFaultRuntime:
    def __init__(
        self, commands: FaultCommandRuntime, lifecycle: FaultLifecycleBackend
    ) -> None:
        self._commands = commands
        self._lifecycle = lifecycle

    def setup_fault_case(self, spec: FaultExecutionSpec) -> FaultSetup:
        return self._lifecycle.setup_fault_case(spec)

    def run_fault_command(self, command: str, target_id: str) -> None:
        self._commands.run_fault_command(command, target_id)

    def wait_for_fault_receipt(
        self, predicate: str, target_id: str, timeout: int
    ) -> FaultReceipt:
        return self._commands.wait_for_fault_receipt(predicate, target_id, timeout)

    def capture_fault_invariant(
        self, spec: FaultExecutionSpec, target_id: str, phase: str
    ) -> FaultSnapshot:
        return self._lifecycle.capture_fault_invariant(spec, target_id, phase)

    def evaluate_fault_oracle(
        self, spec: FaultExecutionSpec, receipt: FaultReceipt,
        setup: FaultSetup, snapshot: FaultSnapshot, phase: str,
    ) -> FaultOracle:
        return self._lifecycle.evaluate_fault_oracle(
            spec, receipt, setup, snapshot, phase)

    def reset_fault_case(self, spec: FaultExecutionSpec, target_id: str) -> None:
        self._lifecycle.reset_fault_case(spec, target_id)

    def cleanup_fault_case(self, spec: FaultExecutionSpec, target_id: str) -> None:
        self._lifecycle.cleanup_fault_case(spec, target_id)
