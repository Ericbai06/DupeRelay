import unittest

from scripts import oni_fault_adapter, oni_integration
from scripts.oni_fault_execution import run_fault_execution
from scripts.test_oni_fault_runtime_fixture import (
    RecordingFaultRuntime,
    execution_spec,
)


class FaultAdapterContractTests(unittest.TestCase):
    def test_text_log_target_adapter_is_retired(self):
        self.assertFalse(hasattr(oni_fault_adapter, "TargetFaultRuntime"))
        self.assertFalse(hasattr(oni_fault_adapter, "parse_fault_command_receipt"))
        self.assertFalse(hasattr(oni_integration, "parse_fault_command_receipt"))
        with self.assertRaises(SystemExit):
            oni_integration.build_parser().parse_args(
                ["fault-execute", "host", "building.destroy-deferred"]
            )

    def test_backend_composition_remains_transport_agnostic(self):
        commands = RecordingFaultRuntime()
        lifecycle = RecordingFaultRuntime()
        runtime = oni_fault_adapter.AdapterBackedFaultRuntime(
            commands, lifecycle
        )

        result = run_fault_execution(
            execution_spec("building.destroy-deferred"), runtime
        )

        self.assertTrue(result["passed"])
        self.assertTrue(commands.commands)


if __name__ == "__main__":
    unittest.main()
