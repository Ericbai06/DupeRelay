from __future__ import annotations

from dataclasses import dataclass
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

from scripts import build_frozen_candidate as build
from scripts import freeze_worktree_candidate as freeze
from scripts.test_freeze_worktree_candidate import FreezeWorktreeCandidateTests


REPO_ROOT = Path(__file__).resolve().parents[1]
PACKAGER = REPO_ROOT / "scripts" / "package_workshop.sh"
STAGE_NAME = "ONI_Together-workshop"
PREVIEW_NAME = "ONI_Together-workshop-preview.png"
VERSIONS_NAME = ".workshop-versions"
CURRENT_NAME = ".workshop-current"
LOCK_NAME = ".workshop-publish.lock"

FAULT_POINTS = (
    "after_lock",
    "before_version_publish",
    "after_version_publish",
    "after_stage_link_ready",
    "after_preview_link_ready",
    "before_current_switch",
    "after_current_switch",
    "after_publish_verify",
)
PRE_SWITCH_POINTS = frozenset(FAULT_POINTS[:6])
VERSION_PUBLISHED_POINTS = frozenset(FAULT_POINTS[2:])
INITIAL_LINK_POINTS = (
    "after_stage_link_ready",
    "after_preview_link_ready",
    "before_current_switch",
)
FAULT_MODES = ("fail", "term")

REQUIRED_RESOURCES = (
    "ONI_Together.mod_mascot.png",
    "ONI_Together.oni_together_logo.png",
    "ONI_Together.discord.png",
    "ONI_Together.playercursor_win.bundle",
    "ONI_Together.playercursor_mac.bundle",
    "ONI_Together.playercursor_lin.bundle",
    "ONI_Together.networkindicators_win.bundle",
    "ONI_Together.networkindicators_mac.bundle",
    "ONI_Together.networkindicators_lin.bundle",
)
EXPECTED_STAGE_PATHS = frozenset({
    "ONI_Together.dll",
    "mod.yaml",
    "mod_info.yaml",
    "translations/de.po",
    "translations/de.mo",
    "LICENSE.md",
    "THIRD_PARTY_NOTICES.md",
})
EXPECTED_WORKSHOP_INPUTS = tuple(
    item for item in build.WORKSHOP_STAGE_INPUTS
    if item[2] in EXPECTED_STAGE_PATHS
)


@dataclass(frozen=True)
class Candidate:
    manifest_path: Path
    manifest_sha256: str
    tree_hash: str
    release_dll_sha256: str
    stage_payloads: dict[str, bytes]
    preview_payload: bytes

    @property
    def version_id(self) -> str:
        return self.manifest_sha256.removeprefix("sha256:")


class PackageWorkshopTransactionTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        cls.temporary = tempfile.TemporaryDirectory(
            prefix="package-workshop-transaction-tests-")
        cls.root = Path(cls.temporary.name)
        cls.source_repo = cls.root / "source"
        cls.source_repo.mkdir()
        cls.game_libs = cls.root / "game-libs"
        cls.publicized = cls.root / "publicized"
        cls.game_libs.mkdir()
        cls.publicized.mkdir()

        cls._git("init", "--quiet")
        cls._git("config", "user.name", "Package Transaction Tests")
        cls._git("config", "user.email", "package@example.invalid")
        for name in freeze.REQUIRED_GAME_DLLS:
            (cls.game_libs / name).write_bytes(
                f"game:{name}\n".encode("ascii"))
        for name in freeze.REQUIRED_PUBLICIZED_DLLS:
            (cls.publicized / name).write_bytes(
                f"publicized:{name}\n".encode("ascii"))
        for relative in freeze.REQUIRED_PROJECT_LOCKS:
            cls._write_source(relative, '{"version":1}\n'.encode("ascii"))
        cls._write_release_contract()

        cls._write_source_variant("old")
        cls._git("add", "-A")
        cls._git("commit", "--quiet", "-m", "synthetic old candidate")
        cls.old = cls._freeze_and_build("old")

        cls._write_source_variant("new")
        cls.new = cls._freeze_and_build("new")

    @classmethod
    def tearDownClass(cls) -> None:
        cls.temporary.cleanup()

    def test_synthetic_schema_v4_candidates_pass_the_real_verifier(
        self,
    ) -> None:
        for candidate in (self.old, self.new):
            with self.subTest(version=candidate.version_id):
                manifest = build.verify_candidate_build_manifest(
                    candidate.manifest_path,
                    expected_tree_hash=candidate.tree_hash,
                    expected_release_dll_sha256=(
                        candidate.release_dll_sha256
                    ),
                )
                self.assertEqual(4, manifest["schemaVersion"])
                self.assertEqual(
                    set(build.SOURCE_EVIDENCE_PATHS),
                    set(manifest["sourceEvidence"]),
                )
                self.assertEqual(
                    set(build.BUILD_CONFIGURATIONS),
                    set(manifest["artifacts"]),
                )
                self.assertEqual(
                    {
                        destination
                        for _, _, destination
                        in EXPECTED_WORKSHOP_INPUTS
                    },
                    {
                        record["destination"]
                        for record in manifest["workshopInputs"]
                    },
                )
                self.assertEqual(
                    {
                        role
                        for _, _, role
                        in build.WORKSHOP_VALIDATION_INPUTS
                    },
                    set(manifest["validationInputs"]),
                )
                audit_record = manifest["releaseAudit"]["result"]
                audit_result = json.loads(
                    (
                        candidate.manifest_path.parent
                        / audit_record["path"]
                    ).read_text(encoding="utf-8")
                )
                self.assertTrue(audit_result["success"])

    def test_semantically_rebound_release_audit_is_rejected_before_publish(
        self,
    ) -> None:
        mutations = {
            "wrong-release-version": lambda result: result.update({
                "assemblyVersion": "1.10.0.0",
            }),
            "previous-release-version": lambda result: result.update({
                "assemblyVersion": "1.10.9.0",
            }),
            "previous-preview-release-version": lambda result: result.update({
                "assemblyVersion": "1.10.10.0",
            }),
            "previous-breathing-release-version": lambda result: result.update({
                "assemblyVersion": "1.10.11.0",
            }),
            "previous-skill-release-version": lambda result: result.update({
                "assemblyVersion": "1.10.12.0",
            }),
            "missing-manifest": lambda result: result.update({
                "matchedManifestTypes": [],
                "missingManifestTypes": ["fixture.Manifest"],
            }),
            "legacy-packet": lambda result: result[
                "legacyPacketTypes"].append("LegacyPacket"),
            "non-embedded-resource": lambda result: result[
                "nonEmbeddedResources"
            ].append("ILRepack.List"),
            "forbidden-marker": lambda result: result[
                "forbiddenStringArtifacts"
            ].append("AgentBridge"),
            "forbidden-symbol": lambda result: result[
                "forbiddenReleaseSymbols"
            ].append("field GameClient::_agentJoinRetryEnabled: AgentJoin"),
        }
        for label, mutate in mutations.items():
            with self.subTest(label=label):
                candidate = self._candidate_with_rebound_audit(
                    label, mutate)
                dist = self._new_path(f"invalid-audit-{label}-dist")

                result = self._run_packager(candidate, dist)

                self.assertNotEqual(
                    0, result.returncode, msg="invalid audit was published")
                self.assertFalse(
                    os.path.lexists(dist),
                    "packager mutated output before rejecting the audit",
                )

    def test_release_description_status_must_match_current_release(self) -> None:
        source = self.source_repo / "workshop" / "description.bbcode"
        original = source.read_bytes()
        cases = (
            ("migration-status", b"Current Stage: Protocol 14 migration, PARTIAL / NO-GO\n"),
            ("old-release-status", b"Current Release: 1.10.0 (Protocol 14)\n"),
            ("previous-release-status", b"Current Release: 1.10.10 (Protocol 14)\n"),
            ("previous-breathing-release-status", b"Current Release: 1.10.11 (Protocol 14)\n"),
            ("previous-skill-release-status", b"Current Release: 1.10.12 (Protocol 14)\n"),
            ("missing-release-status", b"ONI ONLINE release notes\n"),
        )
        try:
            for label, payload in cases:
                with self.subTest(status=label):
                    source.write_bytes(payload)
                    # Freeze the changed description into the actual source
                    # evidence so a digest mismatch cannot mask this gate.
                    candidate = self._freeze_and_build(label)
                    dist = self._new_path(f"invalid-description-{label}-dist")
                    result = self._run_packager(candidate, dist)
                    self.assertNotEqual(0, result.returncode)
                    self.assertIn(
                        "does not declare Release 1.10.13 (Protocol 14)",
                        result.stderr,
                    )
                    self._assert_no_publication(dist)
        finally:
            source.write_bytes(original)

    def test_forbidden_metadata_or_utf16_stage_marker_is_rejected_before_publish(
        self,
    ) -> None:
        cases = (
            (
                "changenote",
                "changenote.txt",
                b"Current release metadata\nAgentBridge\n",
            ),
            (
                "description",
                "description.bbcode",
                b"Current Release: 1.10.13 (Protocol 14)\nAgentBridge\n",
            ),
            (
                "utf16-license",
                "LICENSE.md",
                "allowed stage file\nAgentBridge\n".encode("utf-16"),
            ),
            (
                "generic-debugtools-description",
                "description.bbcode",
                b"Current Release: 1.10.13 (Protocol 14)\nDebugTools\n",
            ),
            (
                "generic-debugtools-stage",
                "LICENSE.md",
                b"allowed stage file\nDebugTools\n",
            ),
        )
        for label, file_name, payload in cases:
            with self.subTest(label=label):
                candidate = self._candidate_with_rebound_named_file(
                    label,
                    file_name,
                    payload,
                )
                dist = self._new_path(f"forbidden-{label}-dist")

                result = self._run_packager(candidate, dist)

                self.assertNotEqual(
                    0,
                    result.returncode,
                    msg="forbidden marker was published\n"
                    + self._command_failure(result),
                )
                self._assert_no_publication(dist)

    def test_missing_or_tampered_changenote_is_rejected_before_publish(
        self,
    ) -> None:
        cases = (
            ("missing", None),
            ("tampered", b"changed after frozen capture\n"),
        )
        for label, payload in cases:
            with self.subTest(label=label):
                candidate = self._candidate_with_unbound_named_file_change(
                    label,
                    "changenote.txt",
                    payload,
                )
                dist = self._new_path(f"changenote-{label}-dist")

                result = self._run_packager(candidate, dist)

                self.assertNotEqual(
                    0,
                    result.returncode,
                    msg="unbound changenote was published\n"
                    + self._command_failure(result),
                )
                self._assert_no_publication(dist)

    def test_initial_publish_and_successful_update_use_one_current_link(
        self,
    ) -> None:
        dist = self._new_path("successful-dist")

        initial = self._run_packager(self.old, dist)
        self.assertEqual(
            0,
            initial.returncode,
            msg=self._command_failure(initial),
        )
        self._assert_published_pair(dist, self.old)
        self._assert_no_transaction_leaks(dist)

        updated = self._run_packager(self.new, dist)
        self.assertEqual(
            0,
            updated.returncode,
            msg=self._command_failure(updated),
        )
        self._assert_published_pair(dist, self.new)
        self._assert_durable_version(dist, self.old)
        self._assertEqualVersionSet(dist, (self.old, self.new))
        self._assert_no_transaction_leaks(dist)

    def test_unmanaged_fixed_outputs_are_refused_without_mutation(
        self,
    ) -> None:
        dist = self._new_path("unmanaged-dist")
        stage = dist / STAGE_NAME
        preview = dist / PREVIEW_NAME
        stage.mkdir(parents=True)
        sentinel_payloads = {
            "sentinel.txt": b"keep unmanaged Workshop stage\n",
            "nested/evidence.bin": b"\x00unmanaged-stage\xff",
        }
        for relative, payload in sentinel_payloads.items():
            path = stage / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(payload)
        preview_payload = b"keep unmanaged preview\n"
        preview.write_bytes(preview_payload)

        refused = self._run_packager(self.old, dist)
        self.assertNotEqual(
            0,
            refused.returncode,
            msg="unmanaged fixed outputs were overwritten",
        )
        self.assertFalse(stage.is_symlink())
        self.assertFalse(preview.is_symlink())
        self.assertEqual(
            sentinel_payloads, self._directory_payloads(stage))
        self.assertEqual(preview_payload, preview.read_bytes())
        self.assertFalse(os.path.lexists(dist / CURRENT_NAME))
        self._assert_no_transaction_leaks(dist)

    def test_update_fault_matrix_keeps_an_atomic_old_or_new_pair(
        self,
    ) -> None:
        baseline = self._new_path("fault-baseline")
        result = self._run_packager(self.old, baseline)
        self.assertEqual(
            0, result.returncode, msg=self._command_failure(result))

        for mode in FAULT_MODES:
            for point in FAULT_POINTS:
                with self.subTest(mode=mode, point=point):
                    dist = self._new_path(f"fault-{mode}-{point}")
                    shutil.copytree(baseline, dist, symlinks=True)

                    failed = self._run_packager(
                        self.new, dist, fault=f"{mode}:{point}")
                    self.assertNotEqual(
                        0,
                        failed.returncode,
                        msg=(
                            f"fault was ignored: {mode}:{point}\n"
                            + self._command_failure(failed)
                        ),
                    )

                    expected = (
                        self.old
                        if point in PRE_SWITCH_POINTS
                        else self.new
                    )
                    self._assert_published_pair(dist, expected)
                    self._assert_durable_version(dist, self.old)

                    expected_versions = [self.old]
                    if point in VERSION_PUBLISHED_POINTS:
                        expected_versions.append(self.new)
                    self._assertEqualVersionSet(
                        dist, expected_versions)
                    self._assert_no_transaction_leaks(dist)

    def test_empty_dist_link_boundary_faults_never_leave_one_output(
        self,
    ) -> None:
        for mode in FAULT_MODES:
            for point in INITIAL_LINK_POINTS:
                with self.subTest(mode=mode, point=point):
                    dist = self._new_path(f"empty-{mode}-{point}")
                    failed = self._run_packager(
                        self.new, dist, fault=f"{mode}:{point}")
                    self.assertNotEqual(
                        0,
                        failed.returncode,
                        msg=(
                            f"fault was ignored: {mode}:{point}\n"
                            + self._command_failure(failed)
                        ),
                    )

                    stage = dist / STAGE_NAME
                    preview = dist / PREVIEW_NAME
                    stage_present = os.path.lexists(stage)
                    preview_present = os.path.lexists(preview)
                    self.assertEqual(
                        stage_present,
                        preview_present,
                        "failed initialization exposed only one fixed output",
                    )
                    if stage_present:
                        self.assertTrue(stage.is_symlink())
                        self.assertTrue(preview.is_symlink())
                        self.assertEqual(
                            f"{CURRENT_NAME}/{STAGE_NAME}",
                            os.readlink(stage),
                        )
                        self.assertEqual(
                            f"{CURRENT_NAME}/{PREVIEW_NAME}",
                            os.readlink(preview),
                        )
                    self.assertFalse(
                        os.path.lexists(dist / CURRENT_NAME))
                    self._assert_durable_version(dist, self.new)
                    self._assert_no_transaction_leaks(dist)

    @classmethod
    def _freeze_and_build(cls, label: str) -> Candidate:
        frozen = cls.root / f"freeze-{label}"
        with mock.patch.object(
            freeze,
            "_capture_release_inputs",
            side_effect=cls._synthetic_release_capture,
        ):
            freeze.freeze_release_candidate(
                cls.source_repo,
                frozen,
                game_libs=cls.game_libs,
                publicized_assemblies=cls.publicized,
            )
        candidate_root = cls.root / f"candidate-{label}"
        result = build.build_frozen_candidate(
            frozen / freeze.MANIFEST_NAME,
            candidate_root,
            dotnet_command="/fake/dotnet",
            command_runner=cls._fake_dotnet,
        )
        manifest_path = candidate_root / build.BUILD_MANIFEST_NAME
        manifest = build.verify_candidate_build_manifest(
            manifest_path,
            expected_tree_hash=str(result["treeHash"]),
            expected_release_dll_sha256=str(
                result["releaseDllSha256"]),
        )

        release = manifest["artifacts"]["Release"]
        stage_payloads = {
            "ONI_Together.dll": (
                candidate_root / release["dll"]["path"]
            ).read_bytes(),
            "mod.yaml": (
                candidate_root
                / release["metadata"]["modYaml"]["path"]
            ).read_bytes(),
            "mod_info.yaml": (
                candidate_root
                / release["metadata"]["modInfoYaml"]["path"]
            ).read_bytes(),
        }
        for record in manifest["workshopInputs"]:
            stage_payloads[record["destination"]] = (
                candidate_root / record["path"]
            ).read_bytes()

        return Candidate(
            manifest_path=manifest_path,
            manifest_sha256=str(result["manifestSha256"]),
            tree_hash=str(result["treeHash"]),
            release_dll_sha256=str(result["releaseDllSha256"]),
            stage_payloads=stage_payloads,
            preview_payload=(
                candidate_root / manifest["preview"]["path"]
            ).read_bytes(),
        )

    @classmethod
    def _synthetic_release_capture(cls, *arguments, **keywords):
        return FreezeWorktreeCandidateTests._synthetic_release_capture(
            cls, *arguments, **keywords)

    @staticmethod
    def _sha256(path: Path) -> str:
        return "sha256:" + hashlib.sha256(path.read_bytes()).hexdigest()

    @classmethod
    def _fake_dotnet(
        cls,
        command: list[str] | tuple[str, ...],
        cwd: Path,
        environment: dict[str, str],
    ) -> bytes:
        del environment
        if command[-1] == "--version":
            return b"9.9.9-package-transaction-test\n"

        if len(command) > 2 and command[1] == "build":
            project = command[2]
            configuration = command[
                command.index("--configuration") + 1]
            if project == "ONI_Together/ONI_Together.csproj":
                output = (
                    cwd / "ONI_Together" / "bin" / configuration
                    / "netstandard2.1"
                )
                output.mkdir(parents=True, exist_ok=True)
                label = (
                    cwd / "transaction-candidate.txt"
                ).read_text(encoding="ascii").strip()
                dll_lines = [
                    *REQUIRED_RESOURCES,
                    f"transaction-candidate-{label}-{configuration}",
                ]
                (output / "ONI_Together.dll").write_text(
                    "\n".join(dll_lines) + "\n",
                    encoding="ascii",
                )
                (output / "mod.yaml").write_text(
                    "staticID: ONI_Together\n",
                    encoding="ascii",
                )
                (output / "mod_info.yaml").write_text(
                    "minimumSupportedBuild: 744825\n"
                    "version: 1.10.13\n"
                    "APIVersion: 2\n",
                    encoding="ascii",
                )
            else:
                if project != build.RELEASE_AUDIT_PROJECT:
                    raise AssertionError(
                        f"unexpected fake build project: {project}")
                output = (
                    cwd / "ONI_Together.HeadlessTests" / "bin"
                    / "Release" / "net8.0"
                )
                output.mkdir(parents=True, exist_ok=True)
                (output / build.RELEASE_AUDIT_ENTRYPOINT).write_bytes(
                    b"synthetic frozen audit runner\n")
            return f"built {project} {configuration}\n".encode("ascii")

        if (
            len(command) > 2
            and str(command[1]).endswith(
                build.RELEASE_AUDIT_ENTRYPOINT)
            and command[2] == "release-audit"
        ):
            if "--dependency-set-digest" not in command:
                raise AssertionError("release audit digest argument is missing")
            result = build.valid_release_audit_result()
            marker_file = cwd / "scripts" / "release_forbidden_markers.txt"
            result["forbiddenMarkerSetSha256"] = (
                "sha256:" + hashlib.sha256(marker_file.read_bytes()).hexdigest()
            )
            return build._canonical_json(result)
        raise AssertionError(f"unexpected fake dotnet command: {command!r}")

    @classmethod
    def _write_source_variant(cls, label: str) -> None:
        cls._write_source(
            "transaction-candidate.txt",
            f"{label}\n".encode("ascii"),
        )
        cls._write_source(
            "workshop/changenote.txt",
            b"Current release metadata\n",
        )
        for source_name, _, destination in EXPECTED_WORKSHOP_INPUTS:
            cls._write_source(
                source_name,
                f"{label}:{destination}\n".encode("utf-8"),
            )
        validation_payloads = {
            "protocolSource": (
                b"public const int Current = 14;\n"
            ),
            "workshopDescription": (
                b"Current Release: 1.10.13 (Protocol 14)\n"
            ),
            "forbiddenMarkerSet": (
                Path(__file__).resolve().parents[1]
                / "scripts" / "release_forbidden_markers.txt"
            ).read_bytes(),
        }
        for source_name, _, role in build.WORKSHOP_VALIDATION_INPUTS:
            payload = (
                b"Current release metadata\n"
                if source_name == "workshop/changenote.txt"
                else validation_payloads[role]
            )
            cls._write_source(
                source_name, payload)
        cls._write_source(
            build.PREVIEW_INPUT[0],
            b"\x89PNG\r\n\x1a\nsynthetic-preview-" + label.encode("ascii"),
        )

    @classmethod
    def _write_release_contract(cls) -> None:
        source_root = Path(__file__).resolve().parents[1]
        for name in ("Directory.Build.props", "Directory.Build.targets"):
            cls._write_source(name, (source_root / name).read_bytes())

    @classmethod
    def _write_source(cls, relative: str, payload: bytes) -> None:
        path = cls.source_repo / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(payload)

    @classmethod
    def _git(cls, *arguments: str) -> str:
        return subprocess.run(
            ["git", "-C", str(cls.source_repo), *arguments],
            check=True,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
        ).stdout.strip()

    def _run_packager(
        self,
        candidate: Candidate,
        dist: Path,
        *,
        fault: str | None = None,
    ) -> subprocess.CompletedProcess[str]:
        environment = dict(os.environ)
        environment.update({
            "PACKAGE_WORKSHOP_DIST": str(dist),
            "CANDIDATE_BUILD_MANIFEST": str(candidate.manifest_path),
            "EXPECTED_CANDIDATE_BUILD_MANIFEST_SHA256": (
                candidate.manifest_sha256
            ),
            "EXPECTED_CANDIDATE_TREE": candidate.tree_hash,
            "EXPECTED_RELEASE_DLL_SHA256": (
                candidate.release_dll_sha256
            ),
            "PYTHON_COMMAND": sys.executable,
            "JQ_COMMAND": shutil.which("jq") or "jq",
        })
        environment.pop("PACKAGE_WORKSHOP_ALLOW_TEST_FAULTS", None)
        environment.pop("PACKAGE_WORKSHOP_TEST_FAULT_AT", None)
        if fault is not None:
            environment["PACKAGE_WORKSHOP_ALLOW_TEST_FAULTS"] = "1"
            environment["PACKAGE_WORKSHOP_TEST_FAULT_AT"] = fault
        return subprocess.run(
            ["sh", str(PACKAGER)],
            cwd=self.root,
            env=environment,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
            check=False,
            timeout=30,
        )

    def _candidate_with_rebound_audit(
        self,
        label: str,
        mutate,
    ) -> Candidate:
        candidate_root = self._new_path(f"invalid-audit-{label}-candidate")
        shutil.copytree(self.old.manifest_path.parent, candidate_root)
        manifest_path = candidate_root / build.BUILD_MANIFEST_NAME
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        audit_record = manifest["releaseAudit"]["result"]
        audit_path = candidate_root / audit_record["path"]
        audit_result = json.loads(audit_path.read_text(encoding="utf-8"))
        mutate(audit_result)
        audit_payload = build._canonical_json(audit_result)
        audit_path.write_bytes(audit_payload)
        audit_record["sha256"] = (
            "sha256:" + hashlib.sha256(audit_payload).hexdigest())
        audit_record["size"] = len(audit_payload)

        manifest_payload = build._canonical_json(manifest)
        manifest_path.write_bytes(manifest_payload)
        digest = hashlib.sha256(manifest_payload).hexdigest()
        (candidate_root / build.BUILD_MANIFEST_DIGEST_NAME).write_text(
            f"{digest}  {build.BUILD_MANIFEST_NAME}\n",
            encoding="ascii",
        )
        return Candidate(
            manifest_path=manifest_path,
            manifest_sha256="sha256:" + digest,
            tree_hash=self.old.tree_hash,
            release_dll_sha256=self.old.release_dll_sha256,
            stage_payloads=self.old.stage_payloads,
            preview_payload=self.old.preview_payload,
        )

    def _candidate_with_rebound_named_file(
        self,
        label: str,
        file_name: str,
        payload: bytes,
    ) -> Candidate:
        candidate_root = self._new_path(f"forbidden-{label}-candidate")
        shutil.copytree(self.old.manifest_path.parent, candidate_root)
        manifest_path = candidate_root / build.BUILD_MANIFEST_NAME
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        records = [
            *manifest["validationInputs"].values(),
            *manifest["workshopInputs"],
        ]
        matching_records = [
            record for record in records
            if Path(str(record["path"])).name == file_name
        ]
        self.assertLessEqual(len(matching_records), 1)
        record = matching_records[0] if matching_records else None
        relative = (
            str(record["path"])
            if record is not None
            else "workshop-inputs/validation/" + file_name
        )
        target = candidate_root / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(payload)
        if record is not None:
            record["sha256"] = (
                "sha256:" + hashlib.sha256(payload).hexdigest())
            record["size"] = len(payload)

        manifest_payload = build._canonical_json(manifest)
        manifest_path.write_bytes(manifest_payload)
        digest = hashlib.sha256(manifest_payload).hexdigest()
        (candidate_root / build.BUILD_MANIFEST_DIGEST_NAME).write_text(
            f"{digest}  {build.BUILD_MANIFEST_NAME}\n",
            encoding="ascii",
        )
        return Candidate(
            manifest_path=manifest_path,
            manifest_sha256="sha256:" + digest,
            tree_hash=self.old.tree_hash,
            release_dll_sha256=self.old.release_dll_sha256,
            stage_payloads=self.old.stage_payloads,
            preview_payload=self.old.preview_payload,
        )

    def _candidate_with_unbound_named_file_change(
        self,
        label: str,
        file_name: str,
        payload: bytes | None,
    ) -> Candidate:
        candidate_root = self._new_path(f"changenote-{label}-candidate")
        shutil.copytree(self.old.manifest_path.parent, candidate_root)
        manifest_path = candidate_root / build.BUILD_MANIFEST_NAME
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        records = manifest["validationInputs"].values()
        matching_records = [
            record for record in records
            if Path(str(record["path"])).name == file_name
        ]
        self.assertLessEqual(len(matching_records), 1)
        relative = (
            str(matching_records[0]["path"])
            if matching_records
            else "workshop-inputs/validation/" + file_name
        )
        target = candidate_root / relative
        if payload is None:
            target.unlink(missing_ok=True)
        else:
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(payload)
        return Candidate(
            manifest_path=manifest_path,
            manifest_sha256=self.old.manifest_sha256,
            tree_hash=self.old.tree_hash,
            release_dll_sha256=self.old.release_dll_sha256,
            stage_payloads=self.old.stage_payloads,
            preview_payload=self.old.preview_payload,
        )

    def _assert_published_pair(
        self,
        dist: Path,
        candidate: Candidate,
    ) -> None:
        current = dist / CURRENT_NAME
        stage = dist / STAGE_NAME
        preview = dist / PREVIEW_NAME
        version = (
            dist / VERSIONS_NAME / candidate.version_id)

        self.assertTrue(current.is_symlink())
        self.assertTrue(stage.is_symlink())
        self.assertTrue(preview.is_symlink())
        self.assertEqual(
            f"{VERSIONS_NAME}/{candidate.version_id}",
            os.readlink(current),
        )
        self.assertEqual(
            f"{CURRENT_NAME}/{STAGE_NAME}",
            os.readlink(stage),
        )
        self.assertEqual(
            f"{CURRENT_NAME}/{PREVIEW_NAME}",
            os.readlink(preview),
        )
        self.assertEqual(
            (version / STAGE_NAME).resolve(strict=True),
            stage.resolve(strict=True),
        )
        self.assertEqual(
            (version / PREVIEW_NAME).resolve(strict=True),
            preview.resolve(strict=True),
        )
        self._assert_durable_version(dist, candidate)
        self.assertEqual(
            {
                CURRENT_NAME,
                STAGE_NAME,
                PREVIEW_NAME,
            },
            self._symlink_paths(dist),
        )

    def _assert_durable_version(
        self,
        dist: Path,
        candidate: Candidate,
    ) -> None:
        version = (
            dist / VERSIONS_NAME / candidate.version_id)
        self.assertTrue(version.is_dir())
        self.assertEqual(
            {STAGE_NAME, PREVIEW_NAME},
            {path.name for path in version.iterdir()},
        )
        stage_payloads = self._directory_payloads(version / STAGE_NAME)
        self.assertEqual(EXPECTED_STAGE_PATHS, set(stage_payloads))
        self.assertEqual(
            candidate.stage_payloads,
            stage_payloads,
        )
        self.assertEqual(
            candidate.preview_payload,
            (version / PREVIEW_NAME).read_bytes(),
        )

    def _assertEqualVersionSet(
        self,
        dist: Path,
        candidates: tuple[Candidate, ...] | list[Candidate],
    ) -> None:
        versions = dist / VERSIONS_NAME
        actual = (
            {path.name for path in versions.iterdir()}
            if versions.is_dir()
            else set()
        )
        self.assertEqual(
            {candidate.version_id for candidate in candidates},
            actual,
        )

    def _assert_no_transaction_leaks(self, dist: Path) -> None:
        self.assertFalse(os.path.lexists(dist / LOCK_NAME))
        self.assertEqual([], list(dist.glob(".package-workshop.*")))

    def _assert_no_publication(self, dist: Path) -> None:
        self.assertFalse(os.path.lexists(dist / CURRENT_NAME))
        self.assertFalse(os.path.lexists(dist / STAGE_NAME))
        self.assertFalse(os.path.lexists(dist / PREVIEW_NAME))
        self.assertFalse((dist / VERSIONS_NAME).exists())
        self._assert_no_transaction_leaks(dist)

    def _new_path(self, prefix: str) -> Path:
        path = Path(tempfile.mkdtemp(
            prefix=prefix + "-", dir=self.root))
        path.rmdir()
        return path

    @staticmethod
    def _directory_payloads(root: Path) -> dict[str, bytes]:
        return {
            path.relative_to(root).as_posix(): path.read_bytes()
            for path in root.rglob("*")
            if path.is_file()
        }

    @staticmethod
    def _symlink_paths(root: Path) -> set[str]:
        result: set[str] = set()
        for directory, directories, files in os.walk(
            root, followlinks=False
        ):
            parent = Path(directory)
            for name in directories + files:
                path = parent / name
                if path.is_symlink():
                    result.add(path.relative_to(root).as_posix())
        return result

    @staticmethod
    def _command_failure(
        result: subprocess.CompletedProcess[str],
    ) -> str:
        return (
            f"returncode={result.returncode}\n"
            f"stdout:\n{result.stdout}\n"
            f"stderr:\n{result.stderr}"
        )


if __name__ == "__main__":
    unittest.main()
