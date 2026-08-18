import argparse
import json
from pathlib import Path
from pathlib import PureWindowsPath
import tempfile
import unittest
from unittest import mock

from scripts import oni_control
from scripts import oni_control_protocol as protocol


class ProtocolTests(unittest.TestCase):
    def test_request_has_exact_v1_fields_and_operation_shape(self):
        request = protocol.make_request(
            "request_1", "query.session", {"includePeers": True})

        self.assertEqual(
            {
                "v": 1,
                "id": "request_1",
                "op": "query.session",
                "args": {"includePeers": True},
            },
            request,
        )
        with self.assertRaisesRegex(protocol.ControlProtocolError, "fields"):
            protocol.validate_request({**request, "extra": True})
        with self.assertRaisesRegex(protocol.ControlProtocolError, "operation"):
            protocol.make_request("request_2", "query", {})
        self.assertEqual(
            "action.tool.dig",
            protocol.make_request("request_3", "action.tool.dig", {})["op"],
        )

    def test_response_requires_result_xor_structured_error(self):
        success = {
            "v": 1, "id": "request_1", "ok": True,
            "result": {"paused": True},
        }
        failure = {
            "v": 1, "id": "request_1", "ok": False,
            "error": {"code": "not_ready", "message": "not ready",
                      "retryable": True},
        }

        self.assertEqual(success, protocol.validate_response(success, "request_1"))
        self.assertEqual(failure, protocol.validate_response(failure, "request_1"))
        with self.assertRaisesRegex(protocol.ControlProtocolError, "payload"):
            protocol.validate_response({**success, "error": failure["error"]})
        with self.assertRaisesRegex(protocol.ControlProtocolError, "does not match"):
            protocol.validate_response(success, "another_request")

    def test_request_and_response_have_separate_bounded_sizes(self):
        oversized_request = protocol.make_request(
            "large-request",
            "query.entities",
            {"value": "x" * protocol.MAX_REQUEST_BYTES},
        )
        with self.assertRaises(protocol.ControlProtocolError) as request_error:
            protocol.encode_json(oversized_request)
        self.assertEqual("request_too_large", request_error.exception.code)

        response = {
            "v": 1,
            "id": "large-response",
            "ok": True,
            "result": {"value": "x" * protocol.MAX_REQUEST_BYTES},
        }
        encoded = json.dumps(response, separators=(",", ":")) + "\n"
        self.assertGreater(len(encoded.encode("utf-8")),
                           protocol.MAX_REQUEST_BYTES)
        self.assertEqual(
            response,
            protocol.decode_json(encoded, expected_id="large-response"),
        )

    def test_mailbox_paths_are_fixed_and_ids_cannot_escape(self):
        paths = protocol.MailboxPaths(Path("/game-data"))

        self.assertEqual(
            Path("/game-data/ONI_Together/AgentBridge/v1/requests/a.json"),
            paths.request("a"),
        )
        self.assertEqual(
            Path("/game-data/ONI_Together/AgentBridge/v1/responses/a.json"),
            paths.response("a"),
        )
        self.assertEqual(
            Path("/game-data/ONI_Together/AgentBridge/v1/artifacts"),
            paths.artifacts,
        )
        with self.assertRaises(protocol.ControlProtocolError):
            paths.request("../escape")

    def test_atomic_write_publishes_final_path_without_temp_residue(self):
        with tempfile.TemporaryDirectory(prefix="oni-control-") as directory:
            path = Path(directory) / "requests" / "atomic.json"
            request = protocol.make_request("atomic", "capabilities", {})

            protocol.atomic_write_json(path, request)

            self.assertEqual(request, json.loads(path.read_text(encoding="utf-8")))
            self.assertEqual(["atomic.json"], [entry.name for entry in path.parent.iterdir()])
            with self.assertRaisesRegex(protocol.ControlProtocolError, "already exists"):
                protocol.atomic_write_json(path, request)


class ParserTests(unittest.TestCase):
    def parse(self, *arguments):
        return oni_control.build_parser().parse_args(arguments)

    def test_parses_every_command_to_frozen_operation(self):
        cases = (
            (("capabilities",), "capabilities", {}),
            (("query", "runtime"), "query.runtime", {}),
            (("action", "tool.dig", "--args", '{"cell":42}'),
             "action.tool.dig", {"cell": 42}),
            (("screenshot", "--args", '{"includeUi":false}'),
             "screenshot", {"includeUi": False}),
            (("session", "host", "--transport", "lan",
              "--address", "100.90.102.77", "--port", "7777"),
             "action.session.host",
             {"transport": "lan", "bindAddress": "100.90.102.77", "port": 7777}),
            (("session", "join", "--transport", "steam",
              "--lobby-code", "ABC-123"),
             "action.session.join",
             {"transport": "steam", "lobbyCode": "ABC-123"}),
            (("session", "terminate"), "action.session.terminate", {}),
        )
        for command, expected_op, expected_args in cases:
            with self.subTest(command=command):
                parsed = self.parse("--target", "host", *command)
                self.assertEqual(
                    (expected_op, expected_args),
                    oni_control.operation_for(parsed),
                )

    def test_args_must_be_json_object(self):
        with self.assertRaisesRegex(argparse.ArgumentTypeError, "JSON object"):
            oni_control.json_object("[]")
        with self.assertRaisesRegex(argparse.ArgumentTypeError, "valid JSON"):
            oni_control.json_object("{")
        with self.assertRaisesRegex(argparse.ArgumentTypeError, "identifier-like"):
            oni_control.semantic_name("../escape")

    def test_args_can_be_loaded_from_utf8_file(self):
        with tempfile.TemporaryDirectory(prefix="oni-control-args-") as directory:
            path = Path(directory) / "query.json"
            path.write_text('{"limit":12}', encoding="utf-8")
            parsed = self.parse(
                "--target", "host", "query", "entities",
                "--args", f"@{path}",
            )

        self.assertEqual(
            ("query.entities", {"limit": 12}),
            oni_control.operation_for(parsed),
        )

    def test_host_has_working_local_defaults(self):
        parsed = self.parse("--target", "host", "capabilities")

        self.assertEqual(
            [("host", "macos", "local")],
            oni_control.resolve_endpoint_specs(parsed),
        )
        self.assertEqual("eric@100.87.209.104", parsed.client)
        self.assertEqual("macos", parsed.client_platform)

    def test_session_arguments_fail_closed(self):
        missing_lan = self.parse(
            "--target", "host", "session", "host", "--transport", "lan")
        with self.assertRaisesRegex(
                protocol.ControlProtocolError, "requires"):
            oni_control.operation_for(missing_lan)
        steam_with_lan = self.parse(
            "--target", "host", "session", "host", "--transport", "steam",
            "--address", "127.0.0.1", "--port", "7777")
        with self.assertRaisesRegex(
                protocol.ControlProtocolError, "does not accept"):
            oni_control.operation_for(steam_with_lan)
        steam_without_artifact = self.parse(
            "--target", "host", "session", "host", "--transport", "steam")
        with self.assertRaisesRegex(
                protocol.ControlProtocolError, "requires --artifact-id"):
            oni_control.operation_for(steam_without_artifact)

    def test_session_host_uses_typed_action_and_save_artifact(self):
        parsed = self.parse(
            "--target", "host", "session", "host", "--transport", "lan",
            "--address", "100.90.102.77", "--port", "7777",
            "--artifact-id", "colony-1",
        )

        self.assertEqual(
            (
                "action.session.host",
                {
                    "bindAddress": "100.90.102.77",
                    "port": 7777,
                    "transport": "lan",
                    "artifactId": "colony-1",
                },
            ),
            oni_control.operation_for(parsed),
        )

    def test_session_join_uses_typed_action_arguments(self):
        parsed = self.parse(
            "--target", "client", "session", "join", "--transport", "steam",
            "--lobby-code", "109775241058992817",
        )

        self.assertEqual(
            (
                "action.session.join",
                {
                    "transport": "steam",
                    "lobbyCode": "109775241058992817",
                },
            ),
            oni_control.operation_for(parsed),
        )

    def test_lobby_password_travels_on_both_session_actions(self):
        """A stated password reaches the game on host and on join alike."""
        host = self.parse(
            "--target", "host", "session", "host", "--transport", "lan",
            "--address", "0.0.0.0", "--port", "7777", "--password", "EXAMPLE_ONLY",
        )
        self.assertEqual(
            "EXAMPLE_ONLY",
            oni_control.operation_for(host)[1]["lobbyPassword"],
        )

        join = self.parse(
            "--target", "client", "session", "join", "--transport", "lan",
            "--address", "100.90.102.77", "--port", "7777",
            "--password", "EXAMPLE_ONLY",
        )
        self.assertEqual(
            "EXAMPLE_ONLY",
            oni_control.operation_for(join)[1]["lobbyPassword"],
        )

        steam = self.parse(
            "--target", "client", "session", "join", "--transport", "steam",
            "--lobby-code", "109775241058992817", "--password", "EXAMPLE_ONLY",
        )
        self.assertEqual(
            "EXAMPLE_ONLY",
            oni_control.operation_for(steam)[1]["lobbyPassword"],
        )

        steam_host = self.parse(
            "--target", "host", "session", "host", "--transport", "steam",
            "--artifact-id", "colony-1", "--password", "EXAMPLE_ONLY",
        )
        self.assertEqual(
            "EXAMPLE_ONLY",
            oni_control.operation_for(steam_host)[1]["lobbyPassword"],
        )

    def test_omitting_the_password_states_the_empty_one(self):
        """No --password is the empty password, not a request to skip a check.

        The field is absent from the payload because the game reads an absent
        field as the empty password -- the same value an open lobby is opened
        with, compared the same way. There is deliberately no flag that asks the
        host not to compare, so this test also pins that the CLI cannot express
        one: the only thing omission can produce is a payload with no password
        in it.
        """
        for argv in (
            ("--target", "host", "session", "host", "--transport", "lan",
             "--address", "0.0.0.0", "--port", "7777"),
            ("--target", "client", "session", "join", "--transport", "lan",
             "--address", "100.90.102.77", "--port", "7777"),
            ("--target", "client", "session", "join", "--transport", "steam",
             "--lobby-code", "109775241058992817"),
        ):
            with self.subTest(argv=argv):
                payload = oni_control.operation_for(self.parse(*argv))[1]
                self.assertNotIn("lobbyPassword", payload)

    def test_over_long_lobby_password_is_refused_before_the_mailbox(self):
        with self.assertRaises(protocol.ControlProtocolError) as failure:
            oni_control.operation_for(self.parse(
                "--target", "host", "session", "host", "--transport", "lan",
                "--address", "0.0.0.0", "--port", "7777",
                "--password", "x" * (oni_control.LOBBY_PASSWORD_MAX_LENGTH + 1),
            ))
        self.assertEqual("invalid_args", failure.exception.code)

    def test_session_terminate_uses_typed_action(self):
        parsed = self.parse("--target", "client", "session", "terminate")

        self.assertEqual(
            ("action.session.terminate", {}),
            oni_control.operation_for(parsed),
        )

    def test_process_quit_is_explicit_and_does_not_use_mailbox(self):
        parsed = self.parse("--target", "host", "process", "quit")
        adapter = mock.Mock()

        with mock.patch.object(
                oni_control, "create_target_adapter", return_value=adapter):
            result = oni_control.execute(parsed)

        adapter.quit_game.assert_called_once_with(parsed.timeout)
        self.assertEqual(
            {"ok": True, "result": {"state": "stopped"}}, result)


class TargetRuleTests(unittest.TestCase):
    def parse(self, command, *rest):
        return oni_control.build_parser().parse_args(
            ("--target", "both", command, *rest))

    def test_both_is_allowed_only_for_capabilities_and_query(self):
        self.assertEqual(
            2, len(oni_control.resolve_endpoint_specs(
                self.parse("capabilities"))))
        self.assertEqual(
            2, len(oni_control.resolve_endpoint_specs(
                self.parse("query", "runtime"))))
        for command in ("action", "session", "screenshot", "process"):
            rest = {
                "action": ("tool.dig",),
                "session": ("terminate",),
                "screenshot": (),
                "process": ("status",),
            }[command]
            with self.subTest(command=command), self.assertRaisesRegex(
                    protocol.ControlProtocolError, "does not allow"):
                oni_control.resolve_endpoint_specs(self.parse(command, *rest))

    def test_query_both_aggregates_host_and_client_responses(self):
        parsed = self.parse("query", "runtime")
        calls = []

        class FakeClient:
            def __init__(self, platform, name):
                self.name = name

            def call(self, op, args, timeout):
                calls.append((self.name, op, args, timeout))
                return {
                    "v": 1, "id": self.name, "ok": True,
                    "result": {"endpoint": self.name},
                }

        result = oni_control.execute(parsed, client_factory=FakeClient)

        self.assertTrue(result["ok"])
        self.assertEqual({"host", "client"}, set(result["targets"]))
        self.assertEqual("query.runtime", calls[0][1])
        self.assertEqual(2, len(calls))

    def test_session_host_waits_for_host_live_state(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "host", "session", "host", "--transport", "steam",
            "--artifact-id", "colony-1",
        ))
        calls = []
        observations = iter((
            {
                "state": "HostArming",
                "inSession": False,
                "role": None,
                "transport": "steam",
            },
            {
                "state": "HostLive",
                "inSession": True,
                "role": "host",
                "transport": "steam",
            },
        ))

        class SessionClient:
            def __init__(self, platform, name):
                pass

            def call(self, op, args, timeout):
                calls.append(op)
                if op == "capabilities":
                    return {
                        "v": 1, "id": "capabilities", "ok": True,
                        "result": {"actionCatalog": [{
                            "name": "session.host", "available": True,
                            "submissionKind": "SessionActivation",
                        }]},
                    }
                if op == "action.session.host":
                    return {
                        "v": 1, "id": "host", "ok": True,
                        "result": {"state": "awaiting-steam-lobby"},
                    }
                return {
                    "v": 1, "id": "query", "ok": True,
                    "result": next(observations),
                }

        with mock.patch.object(oni_control.time, "sleep"):
            result = oni_control.execute(parsed, client_factory=SessionClient)

        self.assertTrue(result["ok"])
        self.assertEqual("completed", result["result"]["state"])
        self.assertEqual(
            ["capabilities", "action.session.host",
             "query.session", "query.session"],
            calls,
        )

    def test_session_host_returns_error_state_without_waiting_for_timeout(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "host", "session", "host", "--transport", "lan",
            "--address", "100.90.102.77", "--port", "7777",
        ))

        class FailedSessionClient:
            def __init__(self, platform, name):
                pass

            def call(self, op, args, timeout):
                if op == "capabilities":
                    return {
                        "v": 1, "id": "capabilities", "ok": True,
                        "result": {"actionCatalog": [{
                            "name": "session.host", "available": True,
                            "submissionKind": "SessionActivation",
                        }]},
                    }
                if op == "action.session.host":
                    return {
                        "v": 1, "id": "host", "ok": True,
                        "result": {"state": "awaiting-native-spawn"},
                    }
                return {
                    "v": 1, "id": "query", "ok": True,
                    "result": {
                        "state": "Terminated",
                        "failed": True,
                        "inSession": False,
                        "detail": "host activation rejected: transport server failed to start.",
                    },
                }

        with self.assertRaises(protocol.ControlProtocolError) as raised:
            oni_control.execute(parsed, client_factory=FailedSessionClient)

        self.assertEqual("session_failed", raised.exception.code)
        self.assertEqual(
            {
                "state": "Terminated",
                "failed": True,
                "inSession": False,
                "detail": "host activation rejected: transport server failed to start.",
            },
            raised.exception.details["session"],
        )
        self.assertEqual(
            "session.host failed: host activation rejected: "
            "transport server failed to start.",
            str(raised.exception),
        )

    @unittest.skip("legacy session.leave is not a supported CLI command")
    def test_session_leave_waits_until_transport_is_disconnected(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "client", "session", "leave",
        ))

        class SessionClient:
            def __init__(self, platform, name):
                pass

            def call(self, op, args, timeout):
                if op == "session.leave":
                    return {
                        "v": 1, "id": "leave", "ok": True,
                        "result": {"state": "disconnect-requested"},
                    }
                return {
                    "v": 1, "id": "query", "ok": True,
                    "result": {
                        "inSession": False,
                        "teardownComplete": True,
                    },
                }

        result = oni_control.execute(parsed, client_factory=SessionClient)

        self.assertTrue(result["ok"])
        self.assertEqual("completed", result["result"]["state"])

    @unittest.skip("legacy session.exit is not a supported CLI command")
    def test_session_exit_waits_for_frontend_without_process_restart(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "client", "session", "terminate",
        ))
        observations = iter((
            {
                "inSession": False, "scene": "backend",
                "transportConnected": False,
                "clientState": "Disconnected",
                "serverState": "Stopped",
                "teardownComplete": True,
            },
            {
                "inSession": False, "scene": "frontend",
                "transportConnected": False,
                "clientState": "Disconnected",
                "serverState": "Stopped",
                "teardownComplete": True,
            },
        ))

        class SessionClient:
            def __init__(self, platform, name):
                pass

            def call(self, op, args, timeout):
                if op == "session.exit":
                    return {
                        "v": 1, "id": "exit", "ok": True,
                        "result": {"state": "frontend-requested"},
                    }
                return {
                    "v": 1, "id": "query", "ok": True,
                    "result": next(observations),
                }

        with mock.patch.object(oni_control.time, "sleep"):
            result = oni_control.execute(parsed, client_factory=SessionClient)

        self.assertTrue(result["ok"])
        self.assertEqual("completed", result["result"]["state"])
        self.assertEqual("frontend", result["result"]["session"]["scene"])

    @unittest.skip("legacy session.exit is not a supported CLI command")
    def test_session_exit_treats_error_as_transitional_until_reset_completes(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "client", "--timeout", "5", "session", "exit",
        ))
        observations = iter((
            {
                "inSession": False,
                "scene": "frontend",
                "state": "Error",
                "clientState": "Disconnected",
                "serverState": "Error",
                "transportConnected": False,
                "teardownComplete": False,
            },
            {
                "inSession": False,
                "scene": "frontend",
                "state": "Error",
                "clientState": "Error",
                "serverState": "Stopped",
                "transportConnected": False,
                "teardownComplete": False,
            },
            {
                "inSession": False,
                "scene": "frontend",
                "state": "Disconnected",
                "clientState": "Disconnected",
                "serverState": "Stopped",
                "transportConnected": False,
                "teardownComplete": True,
            },
        ))

        class SessionClient:
            def __init__(self, platform, name):
                pass

            def call(self, op, args, timeout):
                if op == "session.exit":
                    return {
                        "v": 1, "id": "exit", "ok": True,
                        "result": {"state": "frontend-requested"},
                    }
                return {
                    "v": 1, "id": "query", "ok": True,
                    "result": next(observations),
                }

        with mock.patch.object(oni_control.time, "sleep"):
            result = oni_control.execute(parsed, client_factory=SessionClient)

        self.assertTrue(result["ok"])
        self.assertEqual("completed", result["result"]["state"])
        self.assertEqual(
            "Disconnected", result["result"]["session"]["clientState"])

    def test_interrupted_session_mutation_recovers_by_query_without_replay(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "client", "session", "terminate",
        ))
        calls = []

        class InterruptedSessionClient:
            def __init__(self, platform, name):
                pass

            def call(self, op, args, timeout):
                calls.append(op)
                if op == "capabilities":
                    return {
                        "v": 1, "id": "capabilities", "ok": True,
                        "result": {"actionCatalog": [{
                            "name": "session.terminate", "available": True,
                            "submissionKind": "SessionActivation",
                        }]},
                    }
                if op == "action.session.terminate":
                    return {
                        "v": 1,
                        "id": "interrupted",
                        "ok": False,
                        "error": {
                            "code": "interrupted_unknown_outcome",
                            "message": "unknown",
                            "retryable": False,
                        },
                    }
                return {
                    "v": 1,
                    "id": "query",
                    "ok": True,
                    "result": {
                        "state": "Terminated",
                        "inSession": False,
                    },
                }

        result = oni_control.execute(
            parsed, client_factory=InterruptedSessionClient)

        self.assertTrue(result["ok"])
        self.assertEqual("completed", result["result"]["state"])
        self.assertEqual(
            {
                "code": "interrupted_unknown_outcome",
                "strategy": "query.session",
            },
            result["result"]["outcomeRecovery"],
        )
        self.assertEqual(
            ["capabilities", "action.session.terminate", "query.session"],
            calls,
        )

    def test_session_response_timeout_queries_state_without_replaying_mutation(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "client", "session", "join", "--transport", "lan",
            "--address", "100.90.102.77", "--port", "7777",
        ))
        calls = []

        class TimedOutSessionClient:
            def __init__(self, platform, name):
                pass

            def call(self, op, args, timeout):
                calls.append(op)
                if op == "capabilities":
                    return {
                        "v": 1, "id": "capabilities", "ok": True,
                        "result": {"actionCatalog": [{
                            "name": "session.join", "available": True,
                            "submissionKind": "SessionActivation",
                        }]},
                    }
                if op == "action.session.join":
                    raise protocol.ControlProtocolError(
                        "response_timeout",
                        "unknown",
                        True,
                        {"id": "timed-out"},
                    )
                return {
                    "v": 1,
                    "id": "query",
                    "ok": True,
                    "result": {
                        "state": "ClientLive",
                        "inSession": True,
                        "role": "client",
                        "transport": "lan",
                    },
                }

        result = oni_control.execute(
            parsed, client_factory=TimedOutSessionClient)

        self.assertTrue(result["ok"])
        self.assertEqual("completed", result["result"]["state"])
        self.assertEqual("response_timeout",
                         result["result"]["outcomeRecovery"]["code"])
        self.assertEqual(
            ["capabilities", "action.session.join", "query.session"],
            calls,
        )

    @unittest.skip("process.quit is a separate CLI command")
    def test_session_quit_waits_for_the_game_process_to_stop(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "client", "session", "quit",
        ))

        class SessionClient:
            def __init__(self, platform, name):
                self.transport = mock.Mock()
                self.transport.game_running.side_effect = [True, False]

            def call(self, op, args, timeout):
                return {
                    "v": 1, "id": "quit", "ok": True,
                    "result": {"state": "quit-requested"},
                }

        with mock.patch.object(oni_control.time, "sleep"):
            result = oni_control.execute(parsed, client_factory=SessionClient)

        self.assertTrue(result["ok"])
        self.assertEqual("completed", result["result"]["state"])

    def test_session_join_progress_lease_consumes_product_progress(self):
        lease = oni_control._SessionJoinLease(10.0)
        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 7,
                "appliedThrough": 100,
                "syncPhase": "worldData",
                "progressRevision": 10,
            },
            20.0,
        )
        self.assertIsNone(lease.expired(64.9))

        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 7,
                "appliedThrough": 100,
                "syncPhase": "worldData",
                "progressRevision": 10,
                "lastProgressAgeMs": 0,
            },
            64.9,
        )
        self.assertEqual(
            ("sync_stall", oni_control.SESSION_JOIN_SYNC_STALL_TIMEOUT),
            lease.expired(65.0),
        )

        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 7,
                "appliedThrough": 100,
                "syncPhase": "gridConvergence",
                "progressRevision": 10,
            },
            64.9,
        )
        self.assertIsNone(lease.expired(109.8))

        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 7,
                "appliedThrough": 100,
                "syncPhase": "gridConvergence",
                "progressRevision": 11,
            },
            109.8,
        )
        self.assertIsNone(lease.expired(154.7))

        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 7,
                "appliedThrough": 101,
                "syncPhase": "gridConvergence",
                "progressRevision": 11,
            },
            154.7,
        )
        self.assertIsNone(lease.expired(199.6))

        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 8,
                "appliedThrough": 0,
                "syncPhase": "worldData",
                "progressRevision": 0,
            },
            199.6,
        )
        self.assertEqual(8, lease.snapshot_generation)
        self.assertEqual(0, lease.applied_through)
        self.assertIsNone(lease.expired(244.5))

    def test_session_join_lease_consumes_canonical_join_point_progress(self):
        lease = oni_control._SessionJoinLease(0.0)
        scheduled = {
            "transportConnected": True,
            "connectionGeneration": 4,
            "canonicalGeneration": 9,
            "canonicalState": "CutScheduled",
            "syncPhase": "canonicalCutScheduled",
            "journalFrameCount": 0,
            "journalBytes": 0,
            "lastOrdinal": 30,
            "snapshotReady": False,
            "globalPeerQuorumReady": False,
        }
        lease.observe(scheduled, 10.0)
        self.assertEqual(9, lease.canonical_generation)
        self.assertEqual(30, lease.last_ordinal)
        self.assertIsNone(lease.expired(54.9))

        capturing = {
            **scheduled,
            "canonicalState": "Capturing",
            "syncPhase": "canonicalCapturing",
            "journalFrameCount": 1,
            "journalBytes": 128,
            "lastOrdinal": 31,
        }
        lease.observe(capturing, 54.9)
        self.assertEqual(1, lease.journal_frame_count)
        self.assertIsNone(lease.expired(99.8))

        snapshot = {
            **capturing,
            "canonicalState": "Ready",
            "syncPhase": "canonicalSnapshotReady",
            "snapshotReady": True,
            "appliedThrough": 1,
            "totalParts": 1,
        }
        lease.observe(snapshot, 99.8)
        self.assertTrue(lease.snapshot_ready)
        self.assertEqual(1, lease.applied_through)
        self.assertIsNone(lease.expired(144.7))

        quorum = {
            **snapshot,
            "syncPhase": "canonicalQuorumReady",
            "globalPeerQuorumReady": True,
        }
        lease.observe(quorum, 144.7)
        self.assertTrue(lease.global_peer_quorum_ready)
        self.assertIsNone(lease.expired(189.6))

        next_generation = {
            **scheduled,
            "canonicalGeneration": 10,
            "journalFrameCount": 0,
            "journalBytes": 0,
            "lastOrdinal": 40,
        }
        lease.observe(next_generation, 189.6)
        self.assertEqual(10, lease.canonical_generation)
        self.assertFalse(lease.snapshot_ready)
        self.assertFalse(lease.global_peer_quorum_ready)
        self.assertEqual(0, lease.journal_frame_count)
        self.assertIsNone(lease.expired(234.5))

    def test_session_join_tail_head_and_revision_do_not_renew_lease(self):
        lease = oni_control._SessionJoinLease(0.0)
        tail = {
            "transportConnected": True,
            "connectionGeneration": 4,
            "canonicalGeneration": 9,
            "snapshotGeneration": 7,
            "worldLoadOperationGeneration": 3,
            "worldLoadPhase": "AwaitingTailReplay",
            "syncPhase": "worldLoadAwaitingTailReplay",
            "tailThroughOrdinal": 30,
            "tailHeadOrdinal": 40,
            "journalFrameCount": 10,
            "journalBytes": 1000,
            "lastOrdinal": 40,
            "appliedThrough": 10,
            "progressRevision": 20,
        }
        lease.observe(tail, 10.0)

        lease.observe(
            {
                **tail,
                "tailHeadOrdinal": 50,
                "journalFrameCount": 20,
                "journalBytes": 2000,
                "lastOrdinal": 50,
                "appliedThrough": 20,
                "progressRevision": 30,
                "lastProgressAgeMs": 0,
            },
            54.9,
        )

        self.assertEqual(30, lease.tail_through_ordinal)
        self.assertEqual(-1, lease.progress_revision)
        self.assertEqual(
            ("sync_stall", oni_control.SESSION_JOIN_SYNC_STALL_TIMEOUT),
            lease.expired(55.0),
        )

    def test_session_join_tail_through_ordinal_must_advance_monotonically(self):
        lease = oni_control._SessionJoinLease(0.0)
        tail = {
            "transportConnected": True,
            "connectionGeneration": 4,
            "canonicalGeneration": 9,
            "worldLoadOperationGeneration": 3,
            "worldLoadPhase": "AwaitingTailReplay",
            "syncPhase": "worldLoadAwaitingTailReplay",
            "tailThroughOrdinal": 30,
            "tailHeadOrdinal": 40,
            "progressRevision": 20,
        }
        lease.observe(tail, 10.0)
        lease.observe({**tail, "tailThroughOrdinal": 31}, 54.9)

        self.assertEqual(31, lease.tail_through_ordinal)
        self.assertIsNone(lease.expired(99.8))

        lease.observe(
            {
                **tail,
                "tailThroughOrdinal": 30,
                "tailHeadOrdinal": 50,
                "progressRevision": 30,
            },
            99.8,
        )
        self.assertEqual(31, lease.tail_through_ordinal)
        self.assertEqual(
            ("sync_stall", oni_control.SESSION_JOIN_SYNC_STALL_TIMEOUT),
            lease.expired(99.9),
        )

    def test_session_join_lease_tracks_world_load_generation_and_phase(self):
        lease = oni_control._SessionJoinLease(0.0)
        lease.observe({
            "transportConnected": True,
            "connectionGeneration": 2,
        }, 5.0)
        self.assertIsNone(lease.expired(124.9))
        self.assertEqual(
            ("world_load", oni_control.SESSION_JOIN_WORLD_LOAD_TIMEOUT),
            lease.expired(125.0),
        )

        lease.observe({
            "transportConnected": True,
            "connectionGeneration": 2,
            "worldLoad": {
                "operationGeneration": 7,
                "role": "ClientCanonicalReload",
                "phase": "Loading",
            },
            "syncPhase": "worldLoadLoading",
        }, 80.0)
        self.assertEqual(7, lease.world_load_operation_generation)
        self.assertEqual("Loading", lease.world_load_phase)
        self.assertIsNone(lease.expired(124.9))

        lease.observe({
            "transportConnected": True,
            "connectionGeneration": 2,
            "worldLoadOperationGeneration": 7,
            "worldLoadPhase": "AwaitingWorldSpawn",
            "syncPhase": "worldLoadAwaitingWorldSpawn",
        }, 124.9)
        self.assertEqual("AwaitingWorldSpawn", lease.world_load_phase)
        self.assertIsNone(lease.expired(169.8))

        lease.observe({
            "transportConnected": True,
            "connectionGeneration": 2,
            "worldLoadOperationGeneration": 7,
            "worldLoadPhase": "Loading",
            "syncPhase": "worldLoadLoading",
        }, 169.8)
        self.assertEqual("AwaitingWorldSpawn", lease.world_load_phase)
        self.assertEqual(
            ("sync_stall", oni_control.SESSION_JOIN_SYNC_STALL_TIMEOUT),
            lease.expired(169.9),
        )

        lease.observe({
            "transportConnected": True,
            "connectionGeneration": 2,
            "worldLoadOperationGeneration": 8,
            "worldLoadPhase": "Loading",
            "syncPhase": "worldLoadLoading",
        }, 169.8)
        self.assertEqual(8, lease.world_load_operation_generation)
        self.assertEqual("Loading", lease.world_load_phase)
        self.assertIsNone(lease.expired(214.7))

    def test_session_join_grid_convergence_stalls_without_strict_progress(self):
        lease = oni_control._SessionJoinLease(0.0)
        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 3,
                "appliedThrough": 5277,
                "syncPhase": "gridConvergence",
                "progressRevision": 12,
            },
            20.0,
        )
        for now, revision in ((40.0, 12), (50.0, 11), (64.9, 12)):
            lease.observe(
                {
                    "transportConnected": True,
                    "snapshotGeneration": 3,
                    "appliedThrough": 5277,
                    "syncPhase": "gridConvergence",
                    "progressRevision": revision,
                    "lastProgressAgeMs": 0,
                },
                now,
            )
        self.assertEqual(12, lease.progress_revision)
        self.assertEqual(
            ("sync_stall", oni_control.SESSION_JOIN_SYNC_STALL_TIMEOUT),
            lease.expired(65.0),
        )

    def test_session_join_progress_revision_must_exceed_high_water(self):
        lease = oni_control._SessionJoinLease(0.0)
        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 4,
                "appliedThrough": 200,
                "syncPhase": "gridConvergence",
                "progressRevision": 20,
            },
            10.0,
        )
        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 4,
                "appliedThrough": 200,
                "syncPhase": "gridConvergence",
                "progressRevision": 19,
            },
            40.0,
        )
        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 4,
                "appliedThrough": 200,
                "syncPhase": "gridConvergence",
                "progressRevision": 20,
            },
            54.9,
        )
        self.assertEqual(
            ("sync_stall", oni_control.SESSION_JOIN_SYNC_STALL_TIMEOUT),
            lease.expired(55.0),
        )
        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 4,
                "appliedThrough": 200,
                "syncPhase": "gridConvergence",
                "progressRevision": 21,
            },
            54.9,
        )
        self.assertIsNone(lease.expired(99.8))

    def test_session_join_phase_regression_does_not_renew_lease(self):
        lease = oni_control._SessionJoinLease(0.0)
        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 4,
                "appliedThrough": 200,
                "syncPhase": "gridConvergence",
                "progressRevision": 20,
            },
            10.0,
        )
        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 4,
                "appliedThrough": 200,
                "syncPhase": "worldData",
                "progressRevision": 20,
            },
            54.9,
        )
        self.assertEqual("gridConvergence", lease.sync_phase)
        self.assertEqual(
            ("sync_stall", oni_control.SESSION_JOIN_SYNC_STALL_TIMEOUT),
            lease.expired(55.0),
        )

    def test_session_join_progress_high_water_is_scoped_to_each_phase(self):
        lease = oni_control._SessionJoinLease(0.0)
        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 4,
                "appliedThrough": 200,
                "syncPhase": "deterministicBaseline",
                "progressRevision": 20,
            },
            10.0,
        )
        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 4,
                "appliedThrough": 0,
                "syncPhase": "deterministicBaselineDeferred",
                "progressRevision": 0,
            },
            40.0,
        )
        self.assertEqual(0, lease.applied_through)
        self.assertEqual(0, lease.progress_revision)
        self.assertIsNone(lease.expired(84.9))
        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 4,
                "appliedThrough": 0,
                "syncPhase": "worldData",
                "progressRevision": 0,
            },
            84.9,
        )
        self.assertEqual(0, lease.applied_through)
        self.assertIsNone(lease.expired(129.8))

    def test_session_join_query_failures_still_expire_the_active_lease(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "client", "session", "join", "--transport", "lan",
            "--address", "100.90.102.77", "--port", "7777",
        ))

        class UnresponsiveQueryClient:
            def call(self, op, args, timeout):
                raise protocol.ControlProtocolError(
                    "response_timeout", "query timed out", True)

        response = {
            "v": 1,
            "id": "join",
            "ok": True,
            "result": {"state": "connect-requested"},
        }
        with mock.patch.object(
                oni_control.time,
                "monotonic",
                side_effect=(0.0, 0.0, 0.0, 30.0)):
            with self.assertRaises(protocol.ControlProtocolError) as raised:
                oni_control._wait_for_session(
                    parsed, response, UnresponsiveQueryClient())

        self.assertEqual("session_timeout", raised.exception.code)
        self.assertEqual("connect", raised.exception.details["lease"])
        self.assertEqual(
            "response_timeout",
            raised.exception.details["lastQueryError"]["code"],
        )

    def test_session_join_game_progress_age_aligns_but_does_not_renew(self):
        lease = oni_control._SessionJoinLease(0.0)
        state = {
            "transportConnected": True,
            "snapshotGeneration": 5,
            "appliedThrough": 10,
            "syncPhase": "worldData",
            "progressRevision": 2,
            "lastProgressAgeMs": 40000,
        }
        lease.observe(state, 5.0)
        self.assertEqual(40000, lease.last_progress_age_ms(5.0))
        self.assertEqual(40000, lease.game_last_progress_age_ms(5.0))
        lease.observe(state, 9.0)
        self.assertEqual(44000, lease.last_progress_age_ms(9.0))
        self.assertEqual(44000, lease.game_last_progress_age_ms(9.0))
        self.assertEqual(
            ("sync_stall", oni_control.SESSION_JOIN_SYNC_STALL_TIMEOUT),
            lease.expired(10.0),
        )

    def test_session_join_lease_distinguishes_connect_load_stall_and_cap(self):
        connect = oni_control._SessionJoinLease(0.0)
        self.assertEqual(
            ("connect", oni_control.SESSION_JOIN_CONNECT_TIMEOUT),
            connect.expired(oni_control.SESSION_JOIN_CONNECT_TIMEOUT),
        )

        loading = oni_control._SessionJoinLease(0.0)
        loading.observe({"transportConnected": True}, 5.0)
        self.assertEqual(
            ("world_load", oni_control.SESSION_JOIN_WORLD_LOAD_TIMEOUT),
            loading.expired(5.0 + oni_control.SESSION_JOIN_WORLD_LOAD_TIMEOUT),
        )

        capped = oni_control._SessionJoinLease(0.0)
        capped.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 1,
                "appliedThrough": 0,
            },
            oni_control.SESSION_JOIN_TOTAL_TIMEOUT - 1,
        )
        self.assertEqual(
            ("total", oni_control.SESSION_JOIN_TOTAL_TIMEOUT),
            capped.expired(oni_control.SESSION_JOIN_TOTAL_TIMEOUT),
        )

    def test_session_join_disconnect_switches_back_to_connection_lease(self):
        lease = oni_control._SessionJoinLease(0.0)
        lease.observe(
            {
                "transportConnected": True,
                "snapshotGeneration": 5,
                "appliedThrough": 10,
                "syncPhase": "worldData",
                "progressRevision": 2,
            },
            10.0,
        )
        lease.observe({"transportConnected": False}, 50.0)
        self.assertIsNone(lease.expired(55.0))
        self.assertEqual(
            ("connect", oni_control.SESSION_JOIN_CONNECT_TIMEOUT),
            lease.expired(80.0),
        )

        lease.observe({"transportConnected": True}, 70.0)
        self.assertIsNone(lease.expired(115.0))
        self.assertEqual(
            ("world_load", oni_control.SESSION_JOIN_WORLD_LOAD_TIMEOUT),
            lease.expired(190.0),
        )

    def test_session_join_connection_generation_rotates_world_load_lease(self):
        lease = oni_control._SessionJoinLease(0.0)
        lease.observe({
            "transportConnected": True,
            "connectionGeneration": 3,
            "canonicalGeneration": 8,
            "canonicalState": "Capturing",
            "journalFrameCount": 4,
        }, 10.0)
        self.assertIsNone(lease.expired(54.9))

        lease.observe({
            "transportConnected": True,
            "connectionGeneration": 4,
        }, 54.9)
        self.assertEqual(4, lease.connection_generation)
        self.assertIsNone(lease.last_progress_at)
        self.assertIsNone(lease.expired(174.8))
        self.assertEqual(
            ("world_load", oni_control.SESSION_JOIN_WORLD_LOAD_TIMEOUT),
            lease.expired(174.9),
        )

    def test_session_join_requires_client_live_state(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "client", "session", "join", "--transport", "lan",
            "--address", "100.90.102.77", "--port", "7777",
        ))
        connected = {
            "state": "ClientLoading",
            "inSession": True,
            "role": "client",
            "transport": "lan",
        }
        self.assertFalse(oni_control._session_complete(parsed, connected))
        connected["state"] = "ClientLive"
        self.assertTrue(oni_control._session_complete(parsed, connected))

    def test_session_wait_scopes_errors_to_the_operation_role(self):
        host = oni_control.build_parser().parse_args((
            "--target", "host", "session", "host", "--transport", "lan",
            "--address", "100.90.102.77", "--port", "7777",
        ))
        client = oni_control.build_parser().parse_args((
            "--target", "client", "session", "join", "--transport", "lan",
            "--address", "100.90.102.77", "--port", "7777",
        ))
        hosting = {
            "state": "HostLive",
            "inSession": True,
            "role": "host",
            "transport": "lan",
        }
        joined = {
            "state": "ClientLive",
            "inSession": True,
            "role": "client",
            "transport": "lan",
        }

        self.assertFalse(oni_control._session_failed(host, hosting))
        self.assertTrue(oni_control._session_complete(host, hosting))
        self.assertFalse(oni_control._session_failed(client, joined))
        self.assertTrue(oni_control._session_complete(client, joined))
        self.assertTrue(oni_control._session_failed(
            host, {**hosting, "state": "Terminated", "failed": True}))
        self.assertTrue(oni_control._session_failed(
            client, {**joined, "state": "Terminated", "failed": True}))
        self.assertTrue(oni_control._session_failed(
            host, {**hosting, "state": "Idle", "lastError": "Steam lobby failed"}))

    def test_session_join_surfaces_canonical_and_world_load_failures(self):
        client = oni_control.build_parser().parse_args((
            "--target", "client", "session", "join", "--transport", "lan",
            "--address", "100.90.102.77", "--port", "7777",
        ))
        canonical = {
            "state": "Terminated",
            "failed": True,
            "detail": "client activation rejected: journal overflow",
        }
        world_load = {
            "state": "Terminated",
            "failed": True,
            "detail": "client activation rejected: stale continuation",
        }

        self.assertTrue(oni_control._session_failed(client, canonical))
        self.assertEqual(
            "session.join failed: client activation rejected: journal overflow",
            oni_control._session_failure_message("join", canonical),
        )
        self.assertTrue(oni_control._session_failed(client, world_load))
        self.assertEqual(
            "session.join failed: client activation rejected: stale continuation",
            oni_control._session_failure_message("join", world_load),
        )

    def test_action_both_is_rejected_before_creating_client(self):
        parsed = self.parse("action", "pause")
        client_factory = mock.Mock()

        with self.assertRaises(protocol.ControlProtocolError):
            oni_control.execute(parsed, client_factory=client_factory)

        client_factory.assert_not_called()

    def test_single_target_action_waits_for_matching_two_endpoint_receipts(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "host", "action", "tool.dig",
            "--args", '{"cell":42,"animation_delay":0}',
        ))

        class VerifiedClient:
            def __init__(self, platform, name):
                self.name = name

            def call(self, op, args, timeout):
                if op == "capabilities":
                    return {
                        "v": 1, "id": "capabilities", "ok": True,
                        "result": {"actionCatalog": [{
                            "name": "tool.dig",
                            "available": True,
                            "unavailableReason": None,
                        }]},
                    }
                if op == "action.tool.dig":
                    return {
                        "v": 1, "id": "action", "ok": True,
                        "result": {
                            "correlation": "request",
                            "packetHash": "sha256:packet",
                        },
                    }
                return {
                    "v": 1, "id": self.name, "ok": True,
                    "result": {
                        "packetHash": "sha256:packet",
                        "sequence": "7",
                        "scheduledTick": 10,
                        "executedTick": 10,
                        "beforeHash": "sha256:before",
                        "afterHash": "sha256:after",
                        "state": "executed",
                    },
                }

        result = oni_control.execute(parsed, client_factory=VerifiedClient)

        self.assertTrue(result["ok"])
        self.assertEqual("verified", result["result"]["state"])
        self.assertEqual(["host", "client"], result["result"]["verifiedRoles"])

    def test_repeated_packet_hash_ignores_stale_remote_receipt(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "client", "action", "tool.dig",
            "--args", '{"cell":42,"animation_delay":0}',
        ))
        host_hash_reads = 0

        class RepeatedPacketClient:
            def __init__(self, platform, name):
                self.name = name

            def call(inner_self, op, args, timeout):
                nonlocal host_hash_reads
                if op == "capabilities":
                    return {
                        "v": 1, "id": "capabilities", "ok": True,
                        "result": {"actionCatalog": [{
                            "name": "tool.dig",
                            "available": True,
                            "unavailableReason": None,
                        }]},
                    }
                if op == "action.tool.dig":
                    return {
                        "v": 1, "id": "action", "ok": True,
                        "result": {
                            "correlation": "new-request",
                            "packetHash": "sha256:packet",
                        },
                    }
                if args["correlation"] == "new-request":
                    sequence = "8"
                elif inner_self.name == "local" and host_hash_reads == 0:
                    host_hash_reads += 1
                    sequence = "7"
                else:
                    sequence = "8"
                return {
                    "v": 1, "id": inner_self.name, "ok": True,
                    "result": {
                        "packetHash": "sha256:packet",
                        "sequence": sequence,
                        "scheduledTick": 10,
                        "executedTick": 10,
                        "beforeHash": "sha256:before",
                        "afterHash": "sha256:after",
                        "state": "executed",
                    },
                }

        with mock.patch.object(oni_control.time, "sleep"):
            result = oni_control.execute(
                parsed, client_factory=RepeatedPacketClient)

        self.assertTrue(result["ok"])
        self.assertEqual("8", result["result"]["sequence"])
        self.assertEqual(1, host_hash_reads)

    def test_action_execution_failure_is_returned_without_timeout(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "host", "action", "tool.dig",
            "--args", '{"cell":42,"animation_delay":0}',
        ))

        class FailedClient:
            def __init__(self, platform, name):
                self.name = name

            def call(self, op, args, timeout):
                if op == "capabilities":
                    return {
                        "v": 1, "id": "capabilities", "ok": True,
                        "result": {"actionCatalog": [{
                            "name": "tool.dig",
                            "available": True,
                            "unavailableReason": None,
                        }]},
                    }
                if op == "action.tool.dig":
                    return {
                        "v": 1, "id": "action", "ok": True,
                        "result": {
                            "correlation": "failed-request",
                            "packetHash": "sha256:packet",
                        },
                    }
                return {
                    "v": 1, "id": self.name, "ok": True,
                    "result": {
                        "packetHash": "sha256:packet",
                        "sequence": "9",
                        "state": "execution_failed",
                        "error": "dispatch rejected",
                    },
                }

        with self.assertRaises(protocol.ControlProtocolError) as raised:
            oni_control.execute(parsed, client_factory=FailedClient)

        self.assertEqual("execution_failed", raised.exception.code)
        self.assertEqual("dispatch rejected", str(raised.exception))

    def test_unavailable_action_stops_at_capabilities_with_catalog_reason(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "host", "action", "building.config",
            "--args", '{"target_net_id":41,"property":"door","value":true}',
        ))
        calls = []

        class UnavailableClient:
            def __init__(self, platform, name):
                pass

            def call(self, op, args, timeout):
                calls.append(op)
                return {
                    "v": 1, "id": "capabilities", "ok": True,
                    "result": {"actionCatalog": [{
                        "name": "building.config",
                        "available": False,
                        "unavailableReason": "Requires a registered typed handler.",
                    }]},
                }

        with self.assertRaises(protocol.ControlProtocolError) as raised:
            oni_control.execute(parsed, client_factory=UnavailableClient)

        self.assertEqual("action_unavailable", raised.exception.code)
        self.assertIn("Requires a registered typed handler", str(raised.exception))
        self.assertEqual(["capabilities"], calls)

    def test_query_both_preserves_partial_transport_failure(self):
        parsed = self.parse("query", "runtime")
        calls = []

        class PartialClient:
            def __init__(self, platform, name):
                self.name = name

            def call(self, op, args, timeout):
                calls.append(self.name)
                if self.name == "local":
                    raise RuntimeError("host transport failed")
                return {
                    "v": 1, "id": "client", "ok": True,
                    "result": {"endpoint": "client"},
                }

        result = oni_control.execute(parsed, client_factory=PartialClient)

        self.assertFalse(result["ok"])
        self.assertEqual("client_failure", result["targets"]["host"]["error"]["code"])
        self.assertTrue(result["targets"]["client"]["ok"])
        self.assertEqual(2, len(calls))


class MailboxClientTests(unittest.TestCase):
    def test_call_writes_request_and_reads_matching_response(self):
        with tempfile.TemporaryDirectory(prefix="oni-control-call-") as directory:
            data_root = Path(directory)

            class FakeAdapter:
                def game_data_root(self):
                    return data_root

                @staticmethod
                def game_running():
                    return True

                @staticmethod
                def exists(path):
                    return Path(path).exists()

                @staticmethod
                def read_text(path):
                    return Path(path).read_text(encoding="utf-8")

                @staticmethod
                def size(path):
                    return Path(path).stat().st_size

            class FakeTransport(oni_control.MailboxTransport):
                def __init__(self, platform, name):
                    self.platform = platform
                    self.name = name
                    self.adapter = FakeAdapter()
                    self.paths = protocol.MailboxPaths(data_root)

            paths = protocol.MailboxPaths(data_root)
            paths.responses.mkdir(parents=True)
            paths.response("fixed").write_text(json.dumps({
                "v": 1, "id": "fixed", "ok": True,
                "result": {"role": "host"},
            }), encoding="utf-8")
            client = oni_control.MailboxClient(
                "macos", "local", transport_factory=FakeTransport)

            response = client.call(
                "query.runtime", {}, timeout=0.1, request_id="fixed")

            self.assertEqual("host", response["result"]["role"])
            self.assertEqual(
                "query.runtime",
                json.loads(paths.request("fixed").read_text())["op"],
            )

    def test_response_size_is_rejected_before_body_is_read(self):
        class OversizedResponseTransport:
            def __init__(self, platform, name):
                self.paths = protocol.MailboxPaths(Path("/unused"))

            @staticmethod
            def game_running():
                return True

            @staticmethod
            def write_request(path, value):
                return None

            @staticmethod
            def response_exists(path):
                return True

            @staticmethod
            def response_size(path):
                return protocol.MAX_RESPONSE_BYTES + 1

            @staticmethod
            def read_response(path):
                raise AssertionError("oversized response body must not be read")

        client = oni_control.MailboxClient(
            "macos", "local", transport_factory=OversizedResponseTransport)

        with self.assertRaises(protocol.ControlProtocolError) as raised:
            client.call(
                "capabilities", {}, timeout=1, request_id="oversized-response")

        self.assertEqual("response_too_large", raised.exception.code)
        self.assertEqual(
            protocol.MAX_RESPONSE_BYTES + 1,
            raised.exception.details["bytes"],
        )

    def test_timeout_is_structured_and_retryable(self):
        class MissingResponseTransport:
            def __init__(self, platform, name):
                self.paths = protocol.MailboxPaths(Path("/unused"))

            @staticmethod
            def game_running():
                return True

            @staticmethod
            def write_request(path, value):
                return None

            @staticmethod
            def response_exists(path):
                return False

        client = oni_control.MailboxClient(
            "macos", "local", transport_factory=MissingResponseTransport)

        with self.assertRaises(protocol.ControlProtocolError) as raised:
            client.call("capabilities", {}, timeout=0, request_id="timeout")

        self.assertEqual("response_timeout", raised.exception.code)
        self.assertTrue(raised.exception.retryable)

    def test_game_not_running_is_structured(self):
        class StoppedTransport:
            def __init__(self, platform, name):
                self.paths = protocol.MailboxPaths(Path("/unused"))

            @staticmethod
            def game_running():
                return False

        client = oni_control.MailboxClient(
            "macos", "local", transport_factory=StoppedTransport)

        with self.assertRaises(protocol.ControlProtocolError) as raised:
            client.call("capabilities", {}, timeout=1)

        self.assertEqual("game_not_running", raised.exception.code)
        self.assertTrue(raised.exception.retryable)


class RemoteAtomicWriteTests(unittest.TestCase):
    def test_macos_remote_refuses_existing_request_before_atomic_move(self):
        transport = object.__new__(oni_control.MailboxTransport)
        transport.name = "macmac-mini"
        path = Path("/Users/Test User/Game/requests/request.json")

        with mock.patch.object(
                oni_control.Target, "_remote", return_value="") as remote:
            transport._write_remote_macos(path, '{"v":1}\n')

        command, payload = remote.call_args.args
        self.assertIn("if test -e", command)
        self.assertIn("exit 17", command)
        self.assertIn("mv \"$temporary\"", command)
        self.assertEqual('{"v":1}\n', payload)

    def test_windows_remote_uses_same_directory_temp_and_move(self):
        transport = object.__new__(oni_control.MailboxTransport)
        transport.adapter = mock.Mock()
        path = PureWindowsPath(
            r"C:\Users\Test User\AppData\LocalLow\Klei\Oxygen Not Included"
            r"\ONI_Together\AgentBridge\v1\requests\request.json")

        transport._write_remote_windows(path, '{"v":1}\n')

        script = transport.adapter._powershell.call_args.args[0]
        self.assertIn("$t=$p+'.agent.'+$PID", script)
        self.assertIn("Move-Item -LiteralPath $t -Destination $p", script)
        self.assertIn("if(Test-Path -LiteralPath $p)", script)


if __name__ == "__main__":
    unittest.main()
