import argparse
import json
from pathlib import Path
from pathlib import PureWindowsPath
import tempfile
import itertools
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
              "--address", "192.0.2.20", "--port", "7777"),
             "action.session.host",
             {"transport": "lan", "bindAddress": "192.0.2.20", "port": 7777}),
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
        self.assertEqual("mm", parsed.client)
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
            "--address", "192.0.2.20", "--port", "7777",
            "--artifact-id", "colony-1",
        )

        self.assertEqual(
            (
                "action.session.host",
                {
                    "bindAddress": "192.0.2.20",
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
            "--address", "192.0.2.20", "--port", "7777",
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
             "--address", "192.0.2.20", "--port", "7777"),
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
            "--address", "192.0.2.20", "--port", "7777",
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
            "--address", "192.0.2.20", "--port", "7777",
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

    # The session payload the running build actually returns, taken from a
    # live Steam join 30s in -- the moment the old lease declared it failed.
    # It reached ClientLive ~12s later untouched.
    STEAM_CONNECTING = {
        "availability": "Available",
        "activationState": "ClientJoining",
        "state": "ClientJoining",
        "inSession": False,
        "role": None,
        "transport": "steam",
        "lobbyCode": None,
        "lobbyPasswordRequired": False,
        "worldLoadPhase": "Quarantined",
        "canonicalGeneration": None,
        "clientCanonicalGeneration": None,
        "connectionGeneration": None,
        "clientEpochState": None,
        "isLive": False,
        "pending": False,
        "pendingDetail": "client hello is awaiting authenticated host admission",
        "failed": False,
        "lastError": None,
        "detail": "host admission installed; client snapshot material is pending",
    }

    def test_healthy_steam_connect_survives_the_old_thirty_second_gate(self):
        """The reproduced defect, pinned as a regression.

        Steam lobby resolution reports nothing observable while it runs. The
        lease it replaced read that silence through fields the build stopped
        sending, so it failed every Steam join at exactly 30s while the join
        was healthy. Identical readings must not fail one inside the stall
        budget.
        """
        lease = oni_control._SessionJoinLease(0.0)

        for moment in (1.0, 10.0, 20.0, 30.0, 45.0, 60.0):
            lease.observe(dict(self.STEAM_CONNECTING), moment)
            self.assertIsNone(
                lease.expired(moment),
                f"a healthy Steam join was failed at {moment:g}s")

        live = dict(self.STEAM_CONNECTING)
        live.update({
            "state": "ClientLive", "activationState": "ClientLive",
            "inSession": True, "role": "client", "isLive": True,
            "worldLoadPhase": "Live", "clientEpochState": "Gameplay",
            "canonicalGeneration": 1, "clientCanonicalGeneration": 1,
            "connectionGeneration": 1,
        })
        lease.observe(live, 61.0)
        self.assertIsNone(lease.expired(61.0))

    def test_lease_reads_only_fields_query_session_reports(self):
        """The pin that would have caught this.

        850551e deleted transportConnected, syncPhase, snapshotGeneration and
        the rest from the game side; the lease kept consuming them, so it saw
        no progress ever and silently became a wall clock. A payload made
        only of the retired vocabulary must move nothing.
        """
        lease = oni_control._SessionJoinLease(0.0)
        retired = {
            "transportConnected": True,
            "syncPhase": "worldData",
            "snapshotGeneration": 7,
            "appliedThrough": 100,
            "progressRevision": 10,
            "canonicalState": "Ready",
            "journalFrameCount": 4,
            "journalBytes": 900,
            "lastOrdinal": 30,
            "tailThroughOrdinal": 12,
            "snapshotReady": True,
            "globalPeerQuorumReady": True,
            "lastProgressAgeMs": 0,
        }

        lease.observe(retired, 60.0)

        self.assertEqual(0.0, lease.last_progress_at)
        self.assertEqual({}, lease.ranks)
        self.assertEqual({}, lease.counters)
        self.assertEqual(set(), lease.latched)

    def test_join_expires_only_after_nothing_changes_for_the_stall_budget(self):
        lease = oni_control._SessionJoinLease(0.0)
        lease.observe(dict(self.STEAM_CONNECTING), 5.0)

        self.assertIsNone(
            lease.expired(5.0 + oni_control.SESSION_JOIN_STALL_TIMEOUT - 0.1))
        self.assertEqual(
            ("no_progress", oni_control.SESSION_JOIN_STALL_TIMEOUT),
            lease.expired(5.0 + oni_control.SESSION_JOIN_STALL_TIMEOUT),
        )

    def test_ranked_milestones_renew_the_lease_in_order(self):
        lease = oni_control._SessionJoinLease(0.0)
        for moment, state, phase, epoch in (
                (10.0, "ClientJoining", "Quarantined", None),
                (100.0, "ClientLoading", "Loading", "Loading"),
                (200.0, "ClientLoading", "Loading", "SnapshotValidated"),
                (300.0, "ClientLoading", "Loading", "Prepared"),
                (400.0, "ClientLive", "Live", "Gameplay")):
            lease.observe(
                {
                    "state": state,
                    "worldLoadPhase": phase,
                    "clientEpochState": epoch,
                },
                moment,
            )
            self.assertIsNone(lease.expired(moment))
            self.assertEqual(moment, lease.last_progress_at)

        self.assertEqual(
            {"state": 3, "worldLoadPhase": 2, "clientEpochState": 5},
            lease.ranks,
        )

    def test_repeating_a_milestone_does_not_renew_the_lease(self):
        """Monotone, so a join that flaps still expires.

        A lease that renewed on any change would be renewed forever by two
        readings alternating, which is a stuck join wearing a healthy face.
        """
        lease = oni_control._SessionJoinLease(0.0)
        lease.observe({"state": "ClientLoading"}, 10.0)
        lease.observe({"state": "ClientJoining"}, 20.0)
        lease.observe({"state": "ClientLoading"}, 30.0)
        lease.observe({"state": "ClientJoining"}, 40.0)

        self.assertEqual(10.0, lease.last_progress_at)
        self.assertEqual(
            ("no_progress", oni_control.SESSION_JOIN_STALL_TIMEOUT),
            lease.expired(10.0 + oni_control.SESSION_JOIN_STALL_TIMEOUT),
        )

    def test_counters_and_latches_renew_the_lease_once_each(self):
        lease = oni_control._SessionJoinLease(0.0)
        lease.observe({"connectionGeneration": 1}, 10.0)
        self.assertEqual(10.0, lease.last_progress_at)

        lease.observe({"connectionGeneration": 1}, 20.0)
        self.assertEqual(10.0, lease.last_progress_at)

        lease.observe({"canonicalGeneration": 3}, 30.0)
        self.assertEqual(30.0, lease.last_progress_at)

        lease.observe({"canonicalGeneration": 3, "inSession": True}, 40.0)
        self.assertEqual(40.0, lease.last_progress_at)

        lease.observe({"canonicalGeneration": 3, "inSession": True}, 50.0)
        self.assertEqual(40.0, lease.last_progress_at)
        self.assertEqual({"inSession"}, lease.latched)

    def test_lobby_code_is_the_progress_steam_resolution_offers(self):
        """During Steam lobby resolution nothing else moves.

        Both other bound fields are already set when the join is issued, so
        the lobby id arriving is the one observable event between the request
        and admission.
        """
        lease = oni_control._SessionJoinLease(0.0)
        lease.observe(dict(self.STEAM_CONNECTING), 5.0)

        joined = dict(self.STEAM_CONNECTING)
        joined["lobbyCode"] = "109775241021234567"
        lease.observe(joined, 100.0)

        self.assertEqual(100.0, lease.last_progress_at)
        self.assertEqual("109775241021234567", lease.bound["lobbyCode"])

    def test_a_restarted_join_point_clears_the_high_water_marks(self):
        lease = oni_control._SessionJoinLease(0.0)
        lease.observe(
            {
                "state": "ClientLoading",
                "connectionGeneration": 4,
                "canonicalGeneration": 9,
            },
            10.0,
        )

        lease.observe(
            {
                "state": "ClientJoining",
                "connectionGeneration": 1,
                "canonicalGeneration": 1,
            },
            100.0,
        )

        self.assertEqual(100.0, lease.last_progress_at)
        self.assertEqual(1, lease.restarts)
        self.assertEqual({}, lease.counters)
        self.assertEqual({}, lease.ranks)

        lease.observe({"state": "ClientJoining", "connectionGeneration": 1}, 110.0)
        self.assertEqual(110.0, lease.last_progress_at)

    def test_total_cap_bounds_a_join_that_keeps_restarting(self):
        lease = oni_control._SessionJoinLease(0.0)
        lease.observe({"state": "ClientLive"}, oni_control.SESSION_JOIN_TOTAL_TIMEOUT - 1)

        self.assertEqual(
            ("total", oni_control.SESSION_JOIN_TOTAL_TIMEOUT),
            lease.expired(oni_control.SESSION_JOIN_TOTAL_TIMEOUT),
        )

    def test_stalled_join_reports_where_it_stopped(self):
        lease = oni_control._SessionJoinLease(0.0)
        lease.observe(
            {
                "state": "ClientLoading",
                "worldLoadPhase": "Loading",
                "connectionGeneration": 1,
                "inSession": True,
                "role": "client",
            },
            10.0,
        )

        self.assertEqual("ClientLoading", lease.phase({}))
        self.assertEqual(
            {
                "ranks": {"state": 2, "worldLoadPhase": 1},
                "counters": {"connectionGeneration": 1},
                "latched": ["inSession"],
                "bound": {"role": "client"},
                "restarts": 0,
            },
            lease.milestones(),
        )
        self.assertEqual(90000, lease.last_progress_age_ms(100.0))

    @staticmethod
    def _join_args():
        return oni_control.build_parser().parse_args((
            "--target", "client", "session", "join", "--transport", "lan",
            "--address", "192.0.2.20", "--port", "7777",
        ))

    JOIN_ACCEPTED = {
        "v": 1, "id": "join", "ok": True,
        "result": {"state": "connect-requested"},
    }

    def test_a_peer_whose_process_died_is_named_not_called_a_stall(self):
        """The join gate used to burn its whole budget on a dead peer.

        MailboxClient.call checks the process before every send, so a peer
        that exits reports game_not_running on the next poll. Swallowing that
        into lastQueryError and retrying for 120s produced "no progress for
        120s", which reads as a stalled join and is not what happened.
        """
        polls = []

        class DeadPeerClient:
            def call(self, op, args, timeout):
                polls.append(op)
                raise protocol.ControlProtocolError(
                    "game_not_running",
                    "Oxygen Not Included is not running", True)

        with self.assertRaises(protocol.ControlProtocolError) as raised:
            oni_control._wait_for_session(
                self._join_args(), self.JOIN_ACCEPTED, DeadPeerClient())

        self.assertEqual("peer_process_gone", raised.exception.code)
        self.assertIn("client", str(raised.exception))
        # Terminal: relaunching is a human's call, not a retry.
        self.assertFalse(raised.exception.retryable)
        # And it is noticed on the first poll, not after the stall budget.
        self.assertEqual(1, len(polls))
        self.assertEqual(
            "game_not_running",
            raised.exception.details["lastQueryError"]["code"])

    def test_a_live_peer_that_answers_nothing_is_unresponsive_not_stalled(self):
        """Process alive, mailbox silent -- a wedged game, not a slow join."""
        class SilentPeerClient:
            def call(self, op, args, timeout):
                raise protocol.ControlProtocolError(
                    "response_timeout", "query timed out", True)

        with mock.patch.object(
                oni_control.time, "monotonic",
                side_effect=itertools.chain(
                    (0.0, 0.0, 0.0),
                    itertools.repeat(
                        oni_control.SESSION_PEER_UNRESPONSIVE_TIMEOUT))):
            with self.assertRaises(protocol.ControlProtocolError) as raised:
                oni_control._wait_for_session(
                    self._join_args(), self.JOIN_ACCEPTED, SilentPeerClient())

        self.assertEqual("peer_unresponsive", raised.exception.code)
        self.assertTrue(raised.exception.retryable)
        self.assertEqual(
            "response_timeout",
            raised.exception.details["lastQueryError"]["code"])
        self.assertEqual(
            oni_control.SESSION_PEER_UNRESPONSIVE_TIMEOUT * 1000,
            raised.exception.details["silenceMs"])

    def test_a_peer_that_answers_but_never_advances_is_the_stall(self):
        """The one case that really is a stalled session keeps that name."""
        class AnsweringPeerClient:
            def call(self, op, args, timeout):
                return {
                    "v": 1, "id": "query", "ok": True,
                    "result": dict(TargetRuleTests.STEAM_CONNECTING),
                }

        with mock.patch.object(
                oni_control.time, "monotonic",
                side_effect=itertools.chain(
                    (0.0, 0.0, 0.0, 0.0),
                    itertools.repeat(
                        oni_control.SESSION_JOIN_STALL_TIMEOUT))):
            with self.assertRaises(protocol.ControlProtocolError) as raised:
                oni_control._wait_for_session(
                    self._join_args(), self.JOIN_ACCEPTED,
                    AnsweringPeerClient())

        self.assertEqual("session_timeout", raised.exception.code)
        self.assertEqual("no_progress", raised.exception.details["lease"])

    def test_an_answering_peer_clears_earlier_silence(self):
        """One answer resets the clock; a blip is not an unresponsive peer."""
        liveness = oni_control._PeerLiveness(self._join_args(), 0.0)

        self.assertIsNone(
            liveness.fault(oni_control.SESSION_PEER_UNRESPONSIVE_TIMEOUT - 1))
        liveness.record_answer(oni_control.SESSION_PEER_UNRESPONSIVE_TIMEOUT - 1)
        self.assertIsNone(
            liveness.fault(
                2 * oni_control.SESSION_PEER_UNRESPONSIVE_TIMEOUT - 2))

        code, _ = liveness.fault(
            2 * oni_control.SESSION_PEER_UNRESPONSIVE_TIMEOUT - 1)
        self.assertEqual("peer_unresponsive", code)

    def test_liveness_applies_to_host_and_terminate_waits_too(self):
        """A dead host is a dead host whatever the session action was."""
        parsed = oni_control.build_parser().parse_args((
            "--target", "host", "session", "terminate",
        ))

        class DeadHostClient:
            def call(self, op, args, timeout):
                raise protocol.ControlProtocolError(
                    "game_not_running",
                    "Oxygen Not Included is not running", True)

        with self.assertRaises(protocol.ControlProtocolError) as raised:
            oni_control._wait_for_session(
                parsed, {"v": 1, "id": "t", "ok": True, "result": {}},
                DeadHostClient())

        self.assertEqual("peer_process_gone", raised.exception.code)
        self.assertEqual("host", raised.exception.details["peer"])

    def test_session_join_requires_client_live_state(self):
        parsed = oni_control.build_parser().parse_args((
            "--target", "client", "session", "join", "--transport", "lan",
            "--address", "192.0.2.20", "--port", "7777",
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
            "--address", "192.0.2.20", "--port", "7777",
        ))
        client = oni_control.build_parser().parse_args((
            "--target", "client", "session", "join", "--transport", "lan",
            "--address", "192.0.2.20", "--port", "7777",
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
            "--address", "192.0.2.20", "--port", "7777",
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

    @staticmethod
    def _verifiable_catalog():
        return {
            "v": 1, "id": "capabilities", "ok": True,
            "result": {
                "queries": ["query.proposal_refusals", "query.replay"],
                "actionCatalog": [{
                    "name": "tool.cell_range",
                    "submissionKind": "ProposalIntent",
                    "available": True,
                    "unavailableReason": "",
                }],
            },
        }

    @staticmethod
    def _dig_args():
        return (
            "action", "tool.cell_range", "--args",
            '{"action":"dig","cell_start":200,"cell_end":200,'
            '"distance_from_origin":0,"animation_delay":0,'
            '"priority_class":"basic","priority_value":5,'
            '"enabled_filters":[]}',
        )

    # The queued receipt the bridge actually returns. `causalKey` is on it
    # because that is the key the authority's refusal comes home under; a
    # fixture without it would let --verify's correlation rot unnoticed.
    @staticmethod
    def _queued(causal_key="agent-control.tool.cell_range:4e21"):
        return {
            "v": 1, "id": "action", "ok": True,
            "result": {
                "correlation": "4e21",
                "proposalId": "tools.cell-range.proposal.v1",
                "causalKey": causal_key,
                "state": "queued",
                "scope": "intent_port",
            },
        }

    @staticmethod
    def _refusals(*records):
        return {
            "v": 1, "id": "refusals", "ok": True,
            "result": {"count": len(records), "refusals": list(records)},
        }

    @staticmethod
    def _replay(sequence, generation=1):
        return {
            "v": 1, "id": "replay", "ok": True,
            "result": {
                "availability": "Available",
                "canonicalGeneration": generation,
                "lastAppliedTick": 5000 + sequence,
                "lastExecutedSequence": sequence,
                "stateHash": "0" * 64,
                "detail": f"seq{sequence}",
            },
        }

    @staticmethod
    def _seals(combined, ticks=(41, 42, 43), generation=1,
               phase="PostExecution"):
        return {
            "v": 1, "id": "seals", "ok": True,
            "result": {
                "canonicalGeneration": generation,
                "count": len(ticks),
                "seals": [
                    {"canonicalGeneration": generation, "tick": tick,
                     "lastExecutedSequence": 16, "phase": phase,
                     "combined": combined, "contributors": {},
                     "observations": {}}
                    for tick in ticks
                ],
            },
        }

    @staticmethod
    def _seal(tick, phase, combined, sequence=1, generation=1):
        return {
            "canonicalGeneration": generation, "tick": tick,
            "lastExecutedSequence": sequence, "phase": phase,
            "combined": combined, "contributors": {}, "observations": {},
        }

    def _sealing_client(self, seals_for, submitted):
        """A pair of endpoints that submit once, then serve fixed seals."""
        outer = self

        class SealingClient:
            def __init__(self, platform, name):
                self.name = name

            def call(inner, op, args, timeout):
                if op == "capabilities":
                    return outer._verifiable_catalog()
                if op == "action.tool.cell_range":
                    submitted.append(inner.name)
                    return outer._queued()
                if op == "query.proposal_refusals":
                    return outer._refusals()
                if op == "query.replay":
                    return outer._replay(16 if submitted else 15)
                if op == "query.state_hash_seals":
                    return {
                        "v": 1, "id": "seals", "ok": True,
                        "result": {"seals": seals_for(inner.name)},
                    }
                raise AssertionError(f"unexpected op {op}")

        return SealingClient

    def test_verify_reports_execution_both_ends_reached(self):
        """`queued` and *applied* are two different facts.

        Ingress accepting a proposal is not a simulator having executed it.
        --verify reads the second: both execution cursors past the
        submission, landed on the same sequence, with agreeing state seals.
        """
        parsed = oni_control.build_parser().parse_args(
            ("--target", "host") + self._dig_args() + ("--verify",))
        submitted = []

        class ConvergingClient:
            def __init__(self, platform, name):
                self.name = name

            def call(inner_self, op, args, timeout):
                if op == "capabilities":
                    return self._verifiable_catalog()
                if op == "action.tool.cell_range":
                    submitted.append(inner_self.name)
                    return self._queued()
                if op == "query.proposal_refusals":
                    return self._refusals()
                if op == "query.replay":
                    return self._replay(16 if submitted else 15)
                if op == "query.state_hash_seals":
                    return self._seals("a1b2c3d4e5f60718")
                raise AssertionError(f"unexpected op {op}")

        with mock.patch.object(oni_control.time, "sleep"):
            result = oni_control.execute(parsed, client_factory=ConvergingClient)

        self.assertTrue(result["ok"])
        self.assertEqual("executed", result["result"]["state"])
        self.assertEqual(16, result["result"]["sequence"])
        self.assertEqual(["client", "host"], result["result"]["verifiedRoles"])
        self.assertEqual(
            15,
            result["result"]["executionCursors"]["host"]["before"][
                "lastExecutedSequence"],
        )
        self.assertEqual(
            3, result["result"]["stateHashAgreement"]["comparedSeals"])

    def test_without_verify_the_action_reports_only_that_it_queued(self):
        """The default stays honest rather than becoming optimistic."""
        parsed = oni_control.build_parser().parse_args(
            ("--target", "host") + self._dig_args())
        queried = []

        class QueuingClient:
            def __init__(self, platform, name):
                self.name = name

            def call(inner_self, op, args, timeout):
                queried.append(op)
                if op == "capabilities":
                    return self._verifiable_catalog()
                return {
                    "v": 1, "id": "action", "ok": True,
                    "result": {"correlation": "4e21", "state": "queued",
                               "scope": "intent_port"},
                }

        result = oni_control.execute(parsed, client_factory=QueuingClient)

        self.assertTrue(result["ok"])
        self.assertEqual("queued", result["result"]["state"])
        self.assertNotIn("query.replay", queried)

    def test_a_refused_proposal_reports_the_reason_not_a_timeout(self):
        """The defect this pins, reproduced on two machines.

        `tool.cell_range` with priority_class=top_priority and
        priority_value=9 is refused by the authority the moment it is
        planned. Submitted on the host it came back as an immediate
        `precondition_failed` naming the reason; submitted from a client the
        CLI waited out its budget and reported `verification_timeout` -- "no
        answer arrived" about a question that had been answered, whose answer
        had already been delivered to this very machine.

        Per rwmt an Intent the authority refused has a verdict; only its
        execution is absent. So the wait ends on the verdict and repeats the
        authority's own words, and the code says the *action* was refused
        rather than that verification failed.
        """
        parsed = oni_control.build_parser().parse_args(
            ("--target", "client", "--timeout", "5") + self._dig_args()
            + ("--verify",))
        ops = []
        submitted = []
        refusal = {
            "ordinal": 7,
            "proposalId": "tools.cell-range.proposal.v1",
            "causalKey": "agent-control.tool.cell_range:4e21",
            "reason": "InvalidCommand: Tool priority is invalid.",
        }

        class RefusingClient:
            def __init__(inner, platform, name):
                inner.name = name

            def call(inner, op, args, timeout):
                ops.append((inner.name, op))
                if op == "capabilities":
                    return self._verifiable_catalog()
                if op == "action.tool.cell_range":
                    submitted.append(inner.name)
                    return self._queued()
                if op == "query.proposal_refusals":
                    # The host refuses; the origin machine is where the
                    # refusal is recorded, and it is not recorded before the
                    # proposal that provoked it was sent.
                    if inner.name == "local" or not submitted:
                        return self._refusals()
                    return self._refusals(refusal)
                if op == "query.replay":
                    # Never advances. A refused proposal executes nowhere, so
                    # the cursor is the one thing that cannot end this wait.
                    return self._replay(15)
                raise AssertionError(f"unexpected op {op}")

        with mock.patch.object(oni_control.time, "sleep"):
            with self.assertRaises(protocol.ControlProtocolError) as raised:
                oni_control.execute(parsed, client_factory=RefusingClient)

        self.assertEqual("proposal_refused", raised.exception.code)
        self.assertIn("Tool priority is invalid", str(raised.exception))
        self.assertFalse(raised.exception.retryable)
        self.assertEqual("client", raised.exception.details["submitter"])
        self.assertEqual(
            "agent-control.tool.cell_range:4e21",
            raised.exception.details["causalKey"])
        # It ended *on* the verdict rather than spinning to the deadline: the
        # only replay reads are the two pre-submission baseline reads.
        self.assertEqual(
            2, len([op for _, op in ops if op == "query.replay"]))

    def test_another_submissions_refusal_does_not_answer_this_one(self):
        """Correlation is the whole mechanism, so it is pinned separately.

        A refusal sitting in the ledger for some other proposal is not this
        proposal's verdict. Matching on anything coarser than the submitter's
        own causal key -- the proposal id, say, which every submission of the
        same action shares -- would report a stranger's rejection as this
        caller's.
        """
        parsed = oni_control.build_parser().parse_args(
            ("--target", "client", "--timeout", "0.3") + self._dig_args()
            + ("--verify",))
        submitted = []
        stranger = {
            "ordinal": 7,
            "proposalId": "tools.cell-range.proposal.v1",
            "causalKey": "agent-control.tool.cell_range:0000",
            "reason": "InvalidCommand: Tool priority is invalid.",
        }

        class StrangerClient:
            def __init__(inner, platform, name):
                inner.name = name

            def call(inner, op, args, timeout):
                if op == "capabilities":
                    return self._verifiable_catalog()
                if op == "action.tool.cell_range":
                    submitted.append(inner.name)
                    return self._queued()
                if op == "query.proposal_refusals":
                    return self._refusals(stranger)
                if op == "query.replay":
                    return self._replay(15)
                raise AssertionError(f"unexpected op {op}")

        with mock.patch.object(oni_control.time, "sleep"):
            with self.assertRaises(protocol.ControlProtocolError) as raised:
                oni_control.execute(parsed, client_factory=StrangerClient)

        self.assertEqual("verification_timeout", raised.exception.code)

    def test_a_refusal_already_in_the_ledger_is_not_this_ones_answer(self):
        """The watermark, not just the key.

        The ledger outlives one submission, so a refusal recorded before this
        proposal was sent cannot be its verdict even if the keys were to
        collide. Read before submitting, compared after.
        """
        parsed = oni_control.build_parser().parse_args(
            ("--target", "client", "--timeout", "0.3") + self._dig_args()
            + ("--verify",))
        stale = {
            "ordinal": 7,
            "proposalId": "tools.cell-range.proposal.v1",
            "causalKey": "agent-control.tool.cell_range:4e21",
            "reason": "InvalidCommand: Tool priority is invalid.",
        }

        class StaleLedgerClient:
            def __init__(inner, platform, name):
                inner.name = name

            def call(inner, op, args, timeout):
                if op == "capabilities":
                    return self._verifiable_catalog()
                if op == "action.tool.cell_range":
                    return self._queued()
                if op == "query.proposal_refusals":
                    return self._refusals(stale)
                if op == "query.replay":
                    return self._replay(15)
                raise AssertionError(f"unexpected op {op}")

        with mock.patch.object(oni_control.time, "sleep"):
            with self.assertRaises(protocol.ControlProtocolError) as raised:
                oni_control.execute(parsed, client_factory=StaleLedgerClient)

        self.assertEqual("verification_timeout", raised.exception.code)

    def test_a_refusal_landing_at_the_deadline_is_still_the_answer(self):
        """The read after the loop, before it calls the wait silence.

        The refusal can arrive between the last poll and the deadline.
        Reporting a timeout then would be the original defect again, only
        with a narrower window.
        """
        refusal = {
            "ordinal": 7,
            "proposalId": "tools.cell-range.proposal.v1",
            "causalKey": "agent-control.tool.cell_range:4e21",
            "reason": "InvalidCommand: Tool priority is invalid.",
        }

        class LateLedgerClient:
            def call(inner, op, args, timeout):
                self.assertEqual("query.proposal_refusals", op)
                return self._refusals(refusal)

        cursor = {
            "canonicalGeneration": 1, "lastAppliedTick": 5015,
            "lastExecutedSequence": 15, "detail": "seq15",
        }

        with self.assertRaises(protocol.ControlProtocolError) as raised:
            oni_control._wait_for_execution(
                {}, {"host": cursor, "client": cursor},
                oni_control.time.monotonic() - 1.0,
                {
                    "submitter": "client",
                    "client": LateLedgerClient(),
                    "watermark": 0,
                    "causalKey": "agent-control.tool.cell_range:4e21",
                },
            )

        self.assertEqual("proposal_refused", raised.exception.code)

    def test_verify_refuses_before_submitting_when_refusals_are_unreadable(self):
        """A build that cannot report a refusal cannot tell one from silence.

        Checked before the action is submitted, like every other --verify
        precondition: an action that cannot be verified is refused rather
        than applied and then reported as unverifiable.
        """
        parsed = oni_control.build_parser().parse_args(
            ("--target", "client") + self._dig_args() + ("--verify",))
        submitted = []

        class NoRefusalQueryClient:
            def __init__(inner, platform, name):
                inner.name = name

            def call(inner, op, args, timeout):
                if op == "capabilities":
                    return self._verifiable_catalog()
                if op == "query.replay":
                    return self._replay(15)
                if op == "query.proposal_refusals":
                    return {
                        "v": 1, "id": "refusals", "ok": False,
                        "error": {
                            "code": "unsupported_query",
                            "message": "Unknown query 'proposal_refusals'.",
                            "retryable": False,
                        },
                    }
                submitted.append(op)
                return {"v": 1, "id": "action", "ok": True, "result": {}}

        with self.assertRaises(protocol.ControlProtocolError) as raised:
            oni_control.execute(parsed, client_factory=NoRefusalQueryClient)

        self.assertEqual("verification_unavailable", raised.exception.code)
        self.assertIn("told apart from silence", str(raised.exception))
        self.assertEqual([], submitted)

    def test_a_queued_receipt_without_a_causal_key_is_named_as_such(self):
        """Silence about the correlation key is the defect coming back.

        Without it the CLI cannot recognise the authority's answer when it
        arrives, and every refusal degrades to a timeout again. That is worth
        an error that says so, not a quiet fall back to waiting.
        """
        parsed = oni_control.build_parser().parse_args(
            ("--target", "client", "--timeout", "0.3") + self._dig_args()
            + ("--verify",))

        class KeylessClient:
            def __init__(inner, platform, name):
                inner.name = name

            def call(inner, op, args, timeout):
                if op == "capabilities":
                    return self._verifiable_catalog()
                if op == "action.tool.cell_range":
                    return {
                        "v": 1, "id": "action", "ok": True,
                        "result": {"correlation": "4e21", "state": "queued"},
                    }
                if op == "query.proposal_refusals":
                    return self._refusals()
                if op == "query.replay":
                    return self._replay(15)
                raise AssertionError(f"unexpected op {op}")

        with self.assertRaises(protocol.ControlProtocolError) as raised:
            oni_control.execute(parsed, client_factory=KeylessClient)

        self.assertEqual("verification_failed", raised.exception.code)
        self.assertIn("causalKey", str(raised.exception))

    def test_verify_refuses_a_kind_that_never_reaches_the_simulation(self):
        """Fails closed, and before the action is submitted.

        The path this replaced only engaged for `DeterministicPacket`, which
        no registered action is, so it silently did nothing at all. Silence
        is the failure mode being removed here.
        """
        parsed = oni_control.build_parser().parse_args((
            "--target", "host", "action", "diagnostics.desync_report",
            "--verify",
        ))
        submitted = []

        class ActivationClient:
            def __init__(self, platform, name):
                self.name = name

            def call(self, op, args, timeout):
                if op == "capabilities":
                    return {
                        "v": 1, "id": "capabilities", "ok": True,
                        "result": {"actionCatalog": [{
                            "name": "diagnostics.desync_report",
                            "submissionKind": "SessionActivation",
                            "available": True,
                            "unavailableReason": "",
                        }]},
                    }
                submitted.append(op)
                return {"v": 1, "id": "action", "ok": True, "result": {}}

        with self.assertRaises(protocol.ControlProtocolError) as raised:
            oni_control.execute(parsed, client_factory=ActivationClient)

        self.assertEqual("verification_unsupported", raised.exception.code)
        self.assertEqual([], submitted)

    def test_verify_refuses_before_submitting_when_replay_is_unavailable(self):
        parsed = oni_control.build_parser().parse_args(
            ("--target", "host") + self._dig_args() + ("--verify",))
        submitted = []

        class NoReplayClient:
            def __init__(self, platform, name):
                self.name = name

            def call(inner_self, op, args, timeout):
                if op == "capabilities":
                    return self._verifiable_catalog()
                if op == "query.replay":
                    return {
                        "v": 1, "id": "replay", "ok": False,
                        "error": {
                            "code": "runtime_unavailable",
                            "message": "Typed debug query ingress is unavailable.",
                            "retryable": False,
                        },
                    }
                submitted.append(op)
                return {"v": 1, "id": "action", "ok": True, "result": {}}

        with self.assertRaises(protocol.ControlProtocolError) as raised:
            oni_control.execute(parsed, client_factory=NoReplayClient)

        self.assertEqual("verification_unavailable", raised.exception.code)
        self.assertEqual([], submitted)

    def test_verify_refuses_an_endpoint_outside_a_session(self):
        """No generation means nothing to anchor the two cursors to."""
        parsed = oni_control.build_parser().parse_args(
            ("--target", "host") + self._dig_args() + ("--verify",))
        submitted = []

        class UnboundClient:
            def __init__(self, platform, name):
                self.name = name

            def call(inner_self, op, args, timeout):
                if op == "capabilities":
                    return self._verifiable_catalog()
                if op == "query.replay":
                    return {
                        "v": 1, "id": "replay", "ok": True,
                        "result": {
                            "availability": "Unbound",
                            "canonicalGeneration": None,
                            "lastAppliedTick": 0,
                            "lastExecutedSequence": 0,
                            "detail": "role=none",
                        },
                    }
                submitted.append(op)
                return {"v": 1, "id": "action", "ok": True, "result": {}}

        with self.assertRaises(protocol.ControlProtocolError) as raised:
            oni_control.execute(parsed, client_factory=UnboundClient)

        self.assertEqual("verification_unavailable", raised.exception.code)
        self.assertEqual([], submitted)

    def test_verify_fails_when_the_two_ends_seal_different_states(self):
        parsed = oni_control.build_parser().parse_args(
            ("--target", "host") + self._dig_args() + ("--verify",))
        submitted = []

        class DivergingClient:
            def __init__(self, platform, name):
                self.name = name

            def call(inner_self, op, args, timeout):
                if op == "capabilities":
                    return self._verifiable_catalog()
                if op == "action.tool.cell_range":
                    submitted.append(inner_self.name)
                    return self._queued()
                if op == "query.proposal_refusals":
                    return self._refusals()
                if op == "query.replay":
                    return self._replay(16 if submitted else 15)
                if op == "query.state_hash_seals":
                    return self._seals(
                        "aaaaaaaaaaaaaaaa" if inner_self.name == "local"
                        else "bbbbbbbbbbbbbbbb")
                raise AssertionError(f"unexpected op {op}")

        with mock.patch.object(oni_control.time, "sleep"):
            with self.assertRaises(protocol.ControlProtocolError) as raised:
                oni_control.execute(parsed, client_factory=DivergingClient)

        self.assertEqual("state_hash_mismatch", raised.exception.code)
        self.assertEqual(3, raised.exception.details["comparedSeals"])

    def test_a_pre_post_pair_at_one_tick_compares_as_two_seals(self):
        """The pair that started all this must survive as two comparisons.

        A generation's first tick is sealed before it runs and after, with
        the same tick and the same executed sequence by construction. Keyed
        by tick, one of them was silently dropped.
        """
        submitted = []
        both = [
            self._seal(1, "PreExecution", "1111111111111111"),
            self._seal(1, "PostExecution", "2222222222222222"),
            self._seal(2, "PostExecution", "3333333333333333", sequence=2),
        ]

        with mock.patch.object(oni_control.time, "sleep"):
            result = oni_control.execute(
                oni_control.build_parser().parse_args(
                    ("--target", "host") + self._dig_args() + ("--verify",)),
                client_factory=self._sealing_client(
                    lambda name: list(both), submitted))

        agreement = result["result"]["stateHashAgreement"]
        self.assertEqual(3, agreement["comparedSeals"])
        self.assertEqual(2, agreement["comparedTicks"])
        self.assertEqual([], agreement["mismatches"])
        self.assertNotIn("ambiguousTicks", agreement)

    def test_a_divergence_in_only_the_pre_seal_is_still_caught(self):
        """The sharp proof that both halves of the pair are compared.

        Host and client agree at PostExecution and differ at PreExecution of
        the same tick. A comparator keyed by tick keeps whichever seal came
        last, so it would see agreement and report a clean sync.
        """
        submitted = []

        def seals_for(name):
            return [
                self._seal(
                    1, "PreExecution",
                    "1111111111111111" if name == "local"
                    else "9999999999999999"),
                self._seal(1, "PostExecution", "2222222222222222"),
            ]

        with mock.patch.object(oni_control.time, "sleep"):
            with self.assertRaises(protocol.ControlProtocolError) as raised:
                oni_control.execute(
                    oni_control.build_parser().parse_args(
                        ("--target", "host") + self._dig_args()
                        + ("--verify",)),
                    client_factory=self._sealing_client(seals_for, submitted))

        self.assertEqual("state_hash_mismatch", raised.exception.code)
        self.assertEqual(2, raised.exception.details["comparedSeals"])
        mismatch = raised.exception.details["mismatches"][0]
        self.assertEqual("PreExecution", mismatch["phase"])
        self.assertEqual(1, mismatch["tick"])

    def test_verify_refuses_seals_it_cannot_tell_apart(self):
        """Identical under the full key means the collector is broken."""
        submitted = []

        def seals_for(name):
            return [
                self._seal(1, "PostExecution", "1111111111111111"),
                self._seal(1, "PostExecution", "2222222222222222"),
            ]

        with mock.patch.object(oni_control.time, "sleep"):
            with self.assertRaises(protocol.ControlProtocolError) as raised:
                oni_control.execute(
                    oni_control.build_parser().parse_args(
                        ("--target", "host") + self._dig_args()
                        + ("--verify",)),
                    client_factory=self._sealing_client(seals_for, submitted))

        self.assertEqual("verification_failed", raised.exception.code)
        self.assertIn("no reader can tell", str(raised.exception))
        self.assertEqual("PostExecution", raised.exception.details["phase"])

    def test_a_build_without_the_phase_field_is_named_as_such(self):
        """The likely cause is a stale DLL, so the error should say so."""
        submitted = []

        def seals_for(name):
            return [
                {"tick": 1, "lastExecutedSequence": 1,
                 "combined": "1111111111111111"},
                {"tick": 1, "lastExecutedSequence": 1,
                 "combined": "2222222222222222"},
            ]

        with mock.patch.object(oni_control.time, "sleep"):
            with self.assertRaises(protocol.ControlProtocolError) as raised:
                oni_control.execute(
                    oni_control.build_parser().parse_args(
                        ("--target", "host") + self._dig_args()
                        + ("--verify",)),
                    client_factory=self._sealing_client(seals_for, submitted))

        self.assertEqual("verification_failed", raised.exception.code)
        self.assertIn("predates the seal phase discriminator",
                      str(raised.exception))

    def test_verify_fails_when_the_ends_share_no_sealed_tick(self):
        """No shared tick proves nothing, so it cannot report success."""
        parsed = oni_control.build_parser().parse_args(
            ("--target", "host") + self._dig_args() + ("--verify",))
        submitted = []

        class DisjointClient:
            def __init__(self, platform, name):
                self.name = name

            def call(inner_self, op, args, timeout):
                if op == "capabilities":
                    return self._verifiable_catalog()
                if op == "action.tool.cell_range":
                    submitted.append(inner_self.name)
                    return self._queued()
                if op == "query.proposal_refusals":
                    return self._refusals()
                if op == "query.replay":
                    return self._replay(16 if submitted else 15)
                if op == "query.state_hash_seals":
                    return self._seals(
                        "a1b2c3d4e5f60718",
                        ticks=(41, 42) if inner_self.name == "local" else (81, 82))
                raise AssertionError(f"unexpected op {op}")

        with mock.patch.object(oni_control.time, "sleep"):
            with self.assertRaises(protocol.ControlProtocolError) as raised:
                oni_control.execute(parsed, client_factory=DisjointClient)

        self.assertEqual("verification_failed", raised.exception.code)

    def test_verify_refuses_cursors_straddling_a_canonical_generation(self):
        parsed = oni_control.build_parser().parse_args(
            ("--target", "host") + self._dig_args() + ("--verify",))
        submitted = []

        class RehostedClient:
            def __init__(self, platform, name):
                self.name = name

            def call(inner_self, op, args, timeout):
                if op == "capabilities":
                    return self._verifiable_catalog()
                if op == "action.tool.cell_range":
                    submitted.append(inner_self.name)
                    return self._queued()
                if op == "query.proposal_refusals":
                    return self._refusals()
                if op == "query.replay":
                    return self._replay(
                        16 if submitted else 15, generation=2 if submitted else 1)
                raise AssertionError(f"unexpected op {op}")

        with mock.patch.object(oni_control.time, "sleep"):
            with self.assertRaises(protocol.ControlProtocolError) as raised:
                oni_control.execute(parsed, client_factory=RehostedClient)

        self.assertEqual("verification_failed", raised.exception.code)

    def test_seals_are_scoped_to_the_generation_now_running(self):
        """A rehost restarts tick numbering, so old entries collide.

        The explicit per-seal generation is preferred where the build sends
        one; where it does not, the ring is cut at the last backwards step so
        two agreeing ends are not reported as diverged.
        """
        labelled = [
            {"tick": 9, "combined": "old", "canonicalGeneration": 1},
            {"tick": 1, "combined": "new", "canonicalGeneration": 2},
            {"tick": 2, "combined": "new", "canonicalGeneration": 2},
        ]
        self.assertEqual(
            [{"tick": 1, "combined": "new", "canonicalGeneration": 2},
             {"tick": 2, "combined": "new", "canonicalGeneration": 2}],
            oni_control._latest_generation_segment(labelled),
        )

        unlabelled = [
            {"tick": 8, "combined": "old"},
            {"tick": 9, "combined": "old"},
            {"tick": 1, "combined": "new"},
            {"tick": 2, "combined": "new"},
        ]
        self.assertEqual(
            [{"tick": 1, "combined": "new"}, {"tick": 2, "combined": "new"}],
            oni_control._latest_generation_segment(unlabelled),
        )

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
