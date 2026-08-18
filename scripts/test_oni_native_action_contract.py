import unittest
from unittest import mock

from scripts import oni_integration, oni_target


class TargetAdapterControlBoundaryTests(unittest.TestCase):
    def test_target_adapters_expose_transport_not_text_commands(self):
        for adapter in (
            oni_target.Target("local"),
            oni_target.MacTargetAdapter("local"),
            oni_target.WindowsTargetAdapter("windows-host"),
        ):
            with self.subTest(adapter=type(adapter).__name__):
                self.assertFalse(hasattr(adapter, "submit"))
                self.assertFalse(hasattr(adapter, "invoke_native_action"))
                self.assertFalse(hasattr(adapter, "cleanup_scenario"))


class AgentBridgeScenarioActionTests(unittest.TestCase):
    def test_remote_dig_uses_catalog_then_namespaced_action(self):
        calls = []

        # The bridge exposes the twelve cell tools behind one proposal, the way
        # the game does. There is no `tool.dig` action and never was, so a
        # catalog stubbed with one let this pass while the real run was refused.
        def control(target, operation, arguments, timeout=5.0, **_):
            calls.append((target.name, operation, arguments, timeout))
            if operation == "capabilities":
                return {
                    "actionCatalog": [{
                        "name": "tool.cell_range",
                        "available": True,
                        "unavailableReason": None,
                    }]
                }
            return {"state": "scheduled", "packetHash": "sha256:packet"}

        host = mock.Mock(name="host")
        host.name = "local"
        client = mock.Mock(name="client")
        client.name = "remote"
        runtime = oni_integration.ScenarioRuntime(
            {
                "scenario": "remote-dig",
                "selector": {"kind": "cell", "cell": 95028},
            },
            host,
            client,
        )

        with mock.patch.object(
            oni_integration, "_control_call", side_effect=control
        ):
            result = runtime.invoke_native_action(
                "remote-dig-action", "host"
            )

        self.assertEqual("scheduled", result["state"])
        self.assertEqual("capabilities", calls[0][1])
        self.assertEqual("action.tool.cell_range", calls[1][1])
        self.assertEqual(
            {
                "action": "dig",
                "cell_start": 95028,
                "cell_end": 95028,
                "distance_from_origin": 0,
                "animation_delay": 0,
                "priority_class": "basic",
                "priority_value": 5,
                "enabled_filters": [],
            },
            calls[1][2],
        )

    def test_unavailable_action_fails_with_catalog_reason_before_execute(self):
        host = mock.Mock()
        host.name = "local"
        client = mock.Mock()
        client.name = "remote"
        runtime = oni_integration.ScenarioRuntime(
            {
                "scenario": "door",
                "selector": {"kind": "netId", "netId": 41},
            },
            host,
            client,
        )
        capabilities = {
            "actionCatalog": [{
                "name": "building.config",
                "available": False,
                "unavailableReason": "Requires a registered typed handler.",
            }]
        }

        with mock.patch.object(
            oni_integration, "_control_call", return_value=capabilities
        ) as control, self.assertRaisesRegex(
            oni_integration.ScenarioRuntimeCapabilityError,
            "Requires a registered typed handler",
        ):
            runtime.invoke_native_action("door-action", "host")

        control.assert_called_once_with(host, "capabilities", {})

    def test_scenario_without_exact_packet_fails_during_capability_resolution(self):
        host = mock.Mock()
        host.name = "local"
        runtime = oni_integration.ScenarioRuntime(
            {
                "scenario": "chat",
                "selector": {
                    "kind": "sender",
                    "sender": "76561198000000000",
                },
            },
            host,
            mock.Mock(),
        )

        with mock.patch.object(
            oni_integration,
            "_control_call",
            return_value={"actionCatalog": []},
        ), self.assertRaisesRegex(
            oni_integration.ScenarioRuntimeCapabilityError,
            "no exact production packet action",
        ):
            runtime.invoke_native_action("chat-action", "host")


if __name__ == "__main__":
    unittest.main()
