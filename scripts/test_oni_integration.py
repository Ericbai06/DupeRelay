import json
import unittest
from unittest import mock

from scripts import oni_integration
from scripts import oni_target
from scripts import oni_traffic_evidence


def _seal(entity_digest):
    return {"count": 1, "seals": [{
        "tick": 40, "lastExecutedSequence": 5, "combined": "aa" + entity_digest,
        "contributors": {"grid": "1111", "entity": entity_digest},
        "observations": {},
    }]}


SEALS_AT_5 = _seal("2222")
SEALS_AT_5_DIVERGED = _seal("3333")
REPLAY_AT_5 = {
    "availability": "Available", "canonicalGeneration": 1,
    "lastAppliedTick": 40, "lastExecutedSequence": 5,
    "stateHash": "abcd", "detail": "",
}


class VerdictQuietWindowTests(unittest.TestCase):
    def test_success_waits_for_quiet_window_and_catches_late_divergence(self):
        """A pass that does not hold for the quiet window is not a pass.

        The evidence source is now the typed control-plane queries rather than
        Player.log text, but the rule it feeds is unchanged: a verdict that goes
        green and then diverges inside the quiet window must be reported red.
        """
        agreeing = (
            {"host": SEALS_AT_5, "client": SEALS_AT_5},
            {"host": REPLAY_AT_5, "client": REPLAY_AT_5},
        )
        diverged = (
            {"host": SEALS_AT_5, "client": SEALS_AT_5_DIVERGED},
            {"host": REPLAY_AT_5, "client": REPLAY_AT_5},
        )
        state = {"scenario": "building-lifecycle",
                 "selector": {"kind": "cell", "cell": 12}}

        with mock.patch.object(
                oni_integration, "observe_sync_evidence",
                side_effect=[agreeing, diverged]
        ), mock.patch.object(
                oni_integration.time, "monotonic", side_effect=[0.0, 0.0, 0.25]
        ), mock.patch.object(oni_integration.time, "sleep"):
            verdict = oni_integration.wait_for_verdict(
                state, timeout=0, targets={"host": None, "client": None})

        self.assertFalse(verdict["passed"])
        self.assertIn("contributors entity differs", " ".join(verdict["failures"]))

    def test_quiet_window_pass_requires_comparable_ticks(self):
        """An empty overlap must never read as agreement."""
        empty = ({"host": {"count": 0, "seals": []},
                  "client": {"count": 0, "seals": []}},
                 {"host": REPLAY_AT_5, "client": REPLAY_AT_5})
        state = {"scenario": "door", "selector": {"kind": "netId", "netId": 3}}

        with mock.patch.object(
                oni_integration, "observe_sync_evidence", side_effect=[empty]
        ), mock.patch.object(
                oni_integration.time, "monotonic", side_effect=[0.0, 99.0]
        ), mock.patch.object(oni_integration.time, "sleep"):
            verdict = oni_integration.wait_for_verdict(
                state, timeout=0, targets={"host": None, "client": None})

        self.assertFalse(verdict["passed"])
        self.assertIn("no agreement can be claimed", " ".join(verdict["failures"]))


class McpParsingTests(unittest.TestCase):
    def test_parses_streamable_http_event(self):
        payload = 'event: message\ndata: {"jsonrpc":"2.0","id":1,"result":{"ok":true}}\n\n'

        self.assertEqual({"ok": True}, oni_integration.parse_mcp_response(payload)["result"])

    def test_rejects_non_loopback_mcp_endpoint(self):
        with self.assertRaisesRegex(ValueError, "loopback"):
            oni_integration.McpClient("http://192.0.2.1:8788/mcp/")

    def test_tool_level_error_fails_call(self):
        client = oni_integration.McpClient("http://127.0.0.1:8788/mcp/")
        with mock.patch.object(client, "_call", return_value={"isError": True}):
            with self.assertRaisesRegex(RuntimeError, "MCP tool failed"):
                client.call_tool("world_editor", {"task": "dig"})


class PreflightBoundaryTests(unittest.TestCase):
    def test_mod_enabled_reads_static_id_not_folder_name(self):
        data = {
            "mods": [
                {"staticID": "LIghtJUNction.OniMcp", "enabled": True},
                {"staticID": "ONI_Together", "enabled": False},
            ]
        }

        self.assertTrue(oni_integration.is_mod_enabled(data, "LIghtJUNction.OniMcp"))
        self.assertFalse(oni_integration.is_mod_enabled(data, "ONI_Together"))

    def test_protocol_dlc_and_mcp_role_are_hard_preflight_gates(self):
        facts = {
            "host_status": {"ready": True, "role": "host", "host": "1", "protocol": "12", "dlc": "EXPANSION1_ID"},
            "client_status": {"ready": True, "role": "client", "host": "1", "protocol": "12", "dlc": "EXPANSION1_ID"},
            "host_mcp_enabled": True,
            "client_mcp_enabled": False,
        }

        self.assertEqual([], oni_integration.validate_session_facts(facts))
        facts["client_status"]["protocol"] = "9"
        self.assertIn("protocol v12", " ".join(oni_integration.validate_session_facts(facts)))

    def test_client_mcp_enabled_is_rejected(self):
        facts = {
            "host_status": {"ready": True, "role": "host", "host": "1", "protocol": "12", "dlc": ""},
            "client_status": {"ready": True, "role": "client", "host": "1", "protocol": "12", "dlc": ""},
            "host_mcp_enabled": True,
            "client_mcp_enabled": True,
        }

        self.assertIn("client: OniMcp must be disabled", oni_integration.validate_session_facts(facts))


class TrafficEvidenceTests(unittest.TestCase):
    def test_window_sums_both_endpoints_and_ignores_absolute_baseline(self):
        evidence = {
            "samples": [
                {"host": {"motionCalls": "10", "motionBytes": "100"},
                 "client": {"motionCalls": "20", "motionBytes": "200"}},
                {"host": {"motionCalls": "13", "motionBytes": "160"},
                 "client": {"motionCalls": "25", "motionBytes": "290"}},
            ]
        }

        window = oni_traffic_evidence.window_totals(evidence)

        self.assertEqual(8, window["motionCalls"])
        self.assertEqual(150, window["motionBytes"])

    def test_comparison_requires_sixty_percent_for_every_presentation_metric(self):
        before = {key: 100 for key in oni_traffic_evidence.TRAFFIC_KEYS}
        after = {key: 40 for key in oni_traffic_evidence.TRAFFIC_KEYS}

        accepted = oni_traffic_evidence.compare_totals(before, after)
        after["cursorBytes"] = 41
        rejected = oni_traffic_evidence.compare_totals(before, after)

        self.assertTrue(accepted["passed"])
        self.assertFalse(rejected["passed"])
        self.assertIn("cursorBytes", rejected["failures"])

    def test_health_gate_uses_max_p95_and_native_failures(self):
        samples = []
        for index in range(20):
            samples.append({
                "host": {
                    "txFailures": "0",
                    "steamQueueUsec": str(400_000 if index < 19 else 900_000),
                    "steamUnackedReliableBytes": str(12_000 if index < 19 else 60_000),
                },
                "client": {
                    "txFailures": "0",
                    "steamQueueUsec": "100000",
                    "steamUnackedReliableBytes": "1000",
                },
            })

        result = oni_traffic_evidence.acceptance_health({"samples": samples})

        self.assertTrue(result["passed"])
        self.assertEqual(900.0, result["steamQueueMaxMs"])
        self.assertEqual(400.0, result["steamQueueP95Ms"])

    def test_health_gate_rejects_send_failure(self):
        evidence = {
            "samples": [
                {"host": {"txFailures": "0"}, "client": {"txFailures": "0"}},
                {"host": {"txFailures": "1"}, "client": {"txFailures": "0"}},
            ]
        }

        result = oni_traffic_evidence.acceptance_health(evidence)

        self.assertFalse(result["passed"])
        self.assertIn("txFailures", result["failures"])

    def test_command_window_records_native_send_delta(self):
        before = {"txCalls": "41", "txBytes": "8000", "txFailures": "2"}
        after = {"txCalls": "53", "txBytes": "9200", "txFailures": "2"}

        result = oni_traffic_evidence.command_window(before, after)

        self.assertEqual(12, result["txCalls"])
        self.assertEqual(1200, result["txBytes"])
        self.assertEqual(0, result["txFailures"])

    def test_replay_comparison_requires_fifty_percent_fewer_native_calls(self):
        accepted = oni_traffic_evidence.compare_replay_windows(
            {"txCalls": 100}, {"txCalls": 50})
        rejected = oni_traffic_evidence.compare_replay_windows(
            {"txCalls": 100}, {"txCalls": 51})

        self.assertTrue(accepted["passed"])
        self.assertEqual(50.0, accepted["reductionPercent"])
        self.assertFalse(rejected["passed"])


class AgentBridgeControlTests(unittest.TestCase):
    def test_session_unknown_outcome_is_recovered_by_query_contract(self):
        class TargetStub:
            name = "local"

        responses = (
            {
                "ok": False,
                "error": {
                    "code": "interrupted_unknown_outcome",
                    "message": "unknown",
                    "retryable": False,
                },
            },
            oni_integration.ControlProtocolError(
                "response_timeout", "unknown", True),
        )
        for response in responses:
            class ClientStub:
                def __init__(self, platform, name):
                    pass

                def call(self, operation, arguments, timeout):
                    if isinstance(response, Exception):
                        raise response
                    return response

            with self.subTest(response=type(response).__name__):
                result = oni_integration._control_call(
                    TargetStub(),
                    "action.session.terminate",
                    {},
                    client_factory=ClientStub,
                )
                self.assertEqual("outcome-unknown", result["state"])
                self.assertEqual(
                    "query.session",
                    result["outcomeRecovery"]["strategy"],
                )

    def test_replay_load_measurement_command_is_retired(self):
        compare = oni_integration.build_parser().parse_args([
            "replay-compare", "/tmp/before.json", "/tmp/after.json",
        ])

        self.assertEqual("replay-compare", compare.action)
        with self.assertRaises(SystemExit):
            oni_integration.build_parser().parse_args([
                "replay-measure", "host",
            ])

    def test_text_command_surface_is_not_exposed_by_targets(self):
        self.assertFalse(hasattr(oni_target, "valid_debug_command"))
        self.assertFalse(hasattr(oni_target, "submit_local"))
        self.assertFalse(hasattr(oni_integration, "run_debug_command"))
        for target in (
            oni_integration.Target("local"),
            oni_target.MacTargetAdapter("local"),
            oni_target.WindowsTargetAdapter("windows-host"),
        ):
            with self.subTest(target=type(target).__name__):
                self.assertFalse(hasattr(target, "submit"))
                self.assertFalse(hasattr(target, "invoke_native_action"))

    def test_remote_restart_uses_applescript_and_steam_uri(self):
        target = oni_integration.Target("mm")
        calls = []

        def remote(command, input_text=None):
            calls.append((command, input_text))
            return ""

        with mock.patch.object(target, "_remote", side_effect=remote), \
                mock.patch.object(target, "game_running", side_effect=[True, False, True]), \
                mock.patch.object(oni_target.time, "sleep"):
            target.restart_game(timeout=5)

        self.assertIn("osascript", calls[0][0])
        # rungameid, not run: the short form hands the launch to Steam's own
        # resolver, which on a second machine opened the store page instead of
        # the game.
        self.assertEqual(('open "steam://rungameid/457140"', None), calls[1])

    def test_rejoin_client_parser_requires_explicit_transport(self):
        lan = oni_integration.build_parser().parse_args([
            "rejoin-client", "--transport", "lan",
            "--address", "192.0.2.20", "--port", "7777",
        ])
        steam = oni_integration.build_parser().parse_args([
            "rejoin-client", "--transport", "steam",
            "--lobby-code", "ABC-123",
        ])

        self.assertEqual("lan", lan.transport)
        self.assertEqual(7777, lan.port)
        self.assertEqual("steam", steam.transport)
        self.assertEqual("ABC-123", steam.lobby_code)

    def test_rejoin_client_exits_world_without_restarting_process(self):
        args = oni_integration.build_parser().parse_args([
            "rejoin-client", "--transport", "lan",
            "--address", "192.0.2.20", "--port", "7777",
        ])
        host = mock.Mock()
        client = mock.Mock()
        calls = []

        def control_call(target, operation, arguments, timeout=5.0):
            calls.append((target, operation, arguments, timeout))
            if operation == "capabilities":
                    return {"actions": [
                        "action.session.terminate", "action.session.join"]}
            if operation == "action.session.terminate":
                return {"state": "frontend-requested"}
            if operation == "action.session.join":
                return {"state": "join-requested"}
            session_reads = sum(
                1 for _, name, _, _ in calls if name == "query.session")
            if session_reads == 1:
                return {
                    "connectionGeneration": None,
                    "inSession": False,
                    "state": "Terminated",
                }
            # 1, not 2: connectionGeneration is scoped to a session, so a
            # fresh join restarts it. Every join and rejoin of a live
            # two-machine run reported exactly this. Requiring it to exceed
            # the previous session's left this action unable to finish.
            return {
                "connectionGeneration": 1,
                "inSession": True,
                "transport": "lan",
                "role": "client",
                "state": "ClientLive",
            }

        with mock.patch.object(
                oni_integration, "_control_call", side_effect=control_call):
            result = oni_integration._execute_control_action(
                args, host, client)

        self.assertTrue(result["passed"])
        client.restart_game.assert_not_called()
        self.assertEqual(
            ["capabilities", "action.session.terminate",
             "query.session", "action.session.join", "query.session"],
            [operation for _, operation, _, _ in calls],
        )

    def test_rejoin_client_fails_immediately_on_canonical_join_failure(self):
        args = oni_integration.build_parser().parse_args([
            "rejoin-client", "--transport", "lan",
            "--address", "192.0.2.20", "--port", "7777",
        ])
        host = mock.Mock()
        client = mock.Mock()
        calls = []

        def control_call(target, operation, arguments, timeout=5.0):
            calls.append(operation)
            if operation == "capabilities":
                return {"actions": [
                    "action.session.terminate", "action.session.join"]}
            if operation == "action.session.terminate":
                return {"state": "frontend-requested"}
            if operation == "action.session.join":
                return {"state": "join-requested"}
            session_reads = calls.count("query.session")
            if session_reads == 1:
                return {
                    "connectionGeneration": None,
                    "state": "Terminated",
                }
            return {
                "connectionGeneration": 1,
                "inSession": True,
                "state": "Terminated",
                "failed": True,
                "detail": "client activation rejected: journal overflow",
            }

        with mock.patch.object(
                oni_integration, "_control_call", side_effect=control_call):
            with self.assertRaisesRegex(
                    RuntimeError,
                    "client activation rejected: journal overflow"):
                oni_integration._execute_control_action(
                    args, host, client)

        self.assertEqual(2, calls.count("query.session"))
        client.restart_game.assert_not_called()

    def test_remote_log_read_replaces_partial_utf8_prefix(self):
        target = oni_integration.Target("mm")
        result = mock.Mock(returncode=0, stdout=b"\x80ready\n", stderr=b"")

        with mock.patch.object(oni_target.subprocess, "run", return_value=result):
            text = target._remote("tail -c +2 Player.log")

        self.assertEqual("\ufffdready\n", text)

    def test_reads_and_decodes_status_through_agent_bridge(self):
        class TargetStub:
            name = "local"

        target = TargetStub()
        client = mock.Mock()
        client.call.return_value = {
            "ok": True,
            "result": {
                "ready": True,
                "status": (
                    "role=client;sessionIdentity=lan:192.0.2.20:7777"
                    "%2Fsession-2;protocol=12"
                ),
            },
        }
        factory = mock.Mock(return_value=client)

        status = oni_integration.get_integration_status(
            target, client_factory=factory)

        self.assertTrue(status["ready"])
        self.assertEqual(
            "lan:192.0.2.20:7777/session-2",
            status["sessionIdentity"],
        )
        factory.assert_called_once_with("macos", "local")
        client.call.assert_called_once_with(
            "query.integration_status", {}, 5.0)

    def test_rejects_non_finite_timeout(self):
        for value in ("nan", "inf", "-1"):
            with self.subTest(value=value):
                with self.assertRaisesRegex(
                    oni_integration.argparse.ArgumentTypeError, "finite and non-negative"
                ):
                    oni_integration.nonnegative_float(value)
if __name__ == "__main__":
    unittest.main()
