from __future__ import annotations

import hashlib
import io
import json
from pathlib import Path
import subprocess
import tarfile
import tempfile
import unittest
from unittest import mock

from scripts import build_frozen_candidate as build
from scripts import freeze_worktree_candidate as freeze
from scripts.test_freeze_worktree_candidate import FreezeWorktreeCandidateTests


class BuildFrozenCandidateTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory(
            prefix="build-frozen-candidate-tests-")
        self.root = Path(self.temporary.name)
        self.repo = self.root / "repo"
        self.repo.mkdir()
        self._git("init", "--quiet")
        self._git("config", "user.name", "Candidate Tests")
        self._git("config", "user.email", "candidate@example.invalid")
        self._write("tracked.txt", "candidate source\n")
        for relative in freeze.REQUIRED_PROJECT_LOCKS:
            self._write(relative, '{"version":1}\n')
        for source_name, _, _ in build.WORKSHOP_STAGE_INPUTS:
            self._write(source_name, f"stage:{source_name}\n")
        for source_name, _, _ in build.WORKSHOP_VALIDATION_INPUTS:
            self._write(source_name, f"validation:{source_name}\n")
        self._write(build.PREVIEW_INPUT[0], "preview\n")
        self._write_release_contract()
        self._git("add", "-A")
        self._git("commit", "--quiet", "-m", "candidate")

        self.game_libs = self.root / "game-libs"
        self.publicized = self.root / "publicized"
        self.game_libs.mkdir()
        self.publicized.mkdir()
        for name in freeze.REQUIRED_GAME_DLLS:
            (self.game_libs / name).write_bytes(
                f"game:{name}".encode("ascii"))
        for name in freeze.REQUIRED_PUBLICIZED_DLLS:
            (self.publicized / name).write_bytes(
                f"publicized:{name}".encode("ascii"))

    def tearDown(self) -> None:
        self.temporary.cleanup()

    def test_builds_from_archive_and_binds_artifacts_without_unity(self) -> None:
        frozen = self._freeze_release()
        output = self.root / "build"
        scratch = self.root / "build-scratch"
        scratch.mkdir()
        result = build.build_frozen_candidate(
            frozen / freeze.MANIFEST_NAME,
            output,
            dotnet_command="/fake/dotnet",
            temp_root=scratch,
            command_runner=self._fake_dotnet,
        )
        self.assertEqual([], list(scratch.iterdir()))

        manifest_path = output / build.BUILD_MANIFEST_NAME
        manifest = build.verify_candidate_build_manifest(
            manifest_path,
            expected_tree_hash=result["treeHash"],
            expected_release_dll_sha256=result["releaseDllSha256"],
        )
        self.assertEqual(4, manifest["schemaVersion"])
        self.assertTrue(manifest["build"]["doNotBuildAsMod"])
        self.assertTrue(manifest["build"]["restoreLockedMode"])
        self.assertFalse(
            manifest["build"]["byteReproducibilityClaimed"])
        self.assertNotEqual(
            manifest["artifacts"]["Debug"]["dll"]["sha256"],
            manifest["artifacts"]["Release"]["dll"]["sha256"],
        )
        self.assertEqual(
            {
                destination
                for _, _, destination in build.WORKSHOP_STAGE_INPUTS
            },
            {
                item["destination"]
                for item in manifest["workshopInputs"]
            },
        )
        self.assertEqual(
            {
                "protocolSource",
                "workshopDescription",
                "workshopChangenote",
                "forbiddenMarkerSet",
            },
            set(manifest["validationInputs"]),
        )
        self.assertEqual(
            manifest["artifacts"]["Release"]["dll"]["sha256"],
            manifest["releaseAudit"]["targetReleaseDllSha256"],
        )
        self.assertEqual(
            result["treeHash"],
            manifest["releaseAudit"]["sourceTreeHash"],
        )
        self.assertEqual(
            {
                "project": build.RELEASE_AUDIT_PROJECT,
                "entrypoint": build.RELEASE_AUDIT_ENTRYPOINT,
            },
            manifest["releaseAudit"]["tool"],
        )
        self.assertTrue(json.loads(
            (output / manifest["releaseAudit"]["result"]["path"])
            .read_text(encoding="utf-8")
        )["success"])
        self.assertEqual(
            set(build.SOURCE_EVIDENCE_PATHS),
            set(manifest["sourceEvidence"]),
        )
        self.assertEqual(
            {
                role: relative
                for role, relative in build.SOURCE_EVIDENCE_PATHS.items()
            },
            {
                role: record["path"]
                for role, record in manifest["sourceEvidence"].items()
            },
        )

    def test_release_audit_uses_hash_verified_staged_managed_directory(
        self,
    ) -> None:
        frozen = self._freeze_release()
        output = self.root / "staged-managed-audit"
        expected_hashes = {
            name: self._sha256(self.game_libs / name)
            for name in (
                "Assembly-CSharp.dll",
                "Assembly-CSharp-firstpass.dll",
            )
        }
        fixture_substitute = self.root / "fixture-managed"
        fixture_substitute.mkdir()
        for name in expected_hashes:
            (fixture_substitute / name).write_bytes(
                (self.game_libs / name).read_bytes())

        def runner(
            command: list[str] | tuple[str, ...],
            cwd: Path,
            environment: dict[str, str],
        ) -> bytes:
            is_release_build = (
                len(command) > 2
                and command[1] == "build"
                and command[2] == build.RELEASE_AUDIT_PROJECT
            )
            if is_release_build:
                original = self.game_libs / "Assembly-CSharp.dll"
                original.write_bytes(b"caller-path-mutated-after-staging")

            is_release_audit = (
                len(command) > 2
                and str(command[1]).endswith(
                    build.RELEASE_AUDIT_ENTRYPOINT)
                and command[2] == "release-audit"
            )
            if is_release_audit:
                self.assertIn("--managed-dir", command)
                managed_index = command.index("--managed-dir")
                managed_dir = Path(command[managed_index + 1])
                self.assertTrue(managed_dir.is_absolute())
                self.assertTrue(managed_dir.is_dir())
                self.assertNotEqual(self.game_libs, managed_dir)
                self.assertNotEqual(fixture_substitute, managed_dir)
                for name, expected_hash in expected_hashes.items():
                    self.assertEqual(
                        expected_hash,
                        self._sha256(managed_dir / name),
                    )
            return self._fake_dotnet(command, cwd, environment)

        build.build_frozen_candidate(
            frozen / freeze.MANIFEST_NAME,
            output,
            command_runner=runner,
        )

    def test_build_manifest_binds_frozen_changenote_hash(self) -> None:
        changenote = Path("workshop/changenote.txt")
        payload = b"Frozen candidate changenote\n"
        (self.repo / changenote).parent.mkdir(parents=True, exist_ok=True)
        (self.repo / changenote).write_bytes(payload)
        frozen = self._freeze_release()
        output = self.root / "changenote-build"

        build.build_frozen_candidate(
            frozen / freeze.MANIFEST_NAME,
            output,
            command_runner=self._fake_dotnet,
        )

        manifest = build.verify_candidate_build_manifest(
            output / build.BUILD_MANIFEST_NAME)
        changenote_records = [
            record
            for record in manifest["validationInputs"].values()
            if Path(str(record["path"])).name == "changenote.txt"
        ]
        self.assertEqual(1, len(changenote_records))
        self.assertEqual(
            "sha256:" + hashlib.sha256(payload).hexdigest(),
            changenote_records[0]["sha256"],
        )
        self.assertEqual(4, manifest["schemaVersion"])

    def test_rejects_missing_or_changed_frozen_sibling_input(self) -> None:
        frozen = self._freeze_release()
        missing_name = freeze.REQUIRED_GAME_DLLS[0]
        manifest = json.loads((frozen / freeze.MANIFEST_NAME).read_text(
            encoding="utf-8"))
        records = manifest["releaseInputs"]["dependencySet"]["files"]
        staged = frozen / next(
            record["stagedPath"]
            for record in records
            if record["path"] == missing_name
        )
        staged.unlink()
        with self.assertRaisesRegex(
            build.CandidateBuildError, "is unavailable"
        ):
            build.build_frozen_candidate(
                frozen / freeze.MANIFEST_NAME,
                self.root / "missing-build",
                command_runner=self._fake_dotnet,
            )

        with mock.patch.object(
            freeze,
            "_capture_release_inputs",
            side_effect=self._synthetic_release_capture,
        ):
            frozen = self._freeze_release()
        manifest = json.loads((frozen / freeze.MANIFEST_NAME).read_text(
            encoding="utf-8"))
        records = manifest["releaseInputs"]["dependencySet"]["files"]
        staged = frozen / next(
            record["stagedPath"]
            for record in records
            if record["path"] == missing_name
        )
        staged.write_bytes(b"wrong frozen sibling")
        with self.assertRaisesRegex(
            build.CandidateBuildError, "SHA-256/size mismatch"
        ):
            build.build_frozen_candidate(
                frozen / freeze.MANIFEST_NAME,
                self.root / "changed-build",
                command_runner=self._fake_dotnet,
            )

    def test_build_ignores_mutated_caller_roots_after_freeze(self) -> None:
        frozen = self._freeze_release()
        for name in freeze.REQUIRED_GAME_DLLS:
            (self.game_libs / name).write_bytes(b"caller resolver mutated")
        for name in freeze.REQUIRED_PUBLICIZED_DLLS:
            (self.publicized / name).write_bytes(b"caller publicized mutated")

        output = self.root / "caller-roots-ignored"
        build.build_frozen_candidate(
            frozen / freeze.MANIFEST_NAME,
            output,
            command_runner=self._fake_dotnet,
        )
        self.assertTrue((output / build.BUILD_MANIFEST_NAME).is_file())

    def test_rejects_generic_freeze_without_release_inputs(self) -> None:
        frozen = self.root / "generic-freeze"
        freeze.freeze_worktree_candidate(self.repo, frozen)
        with self.assertRaisesRegex(
            build.CandidateBuildError,
            "strict release input schema/profile is invalid",
        ):
            build.build_frozen_candidate(
                frozen / freeze.MANIFEST_NAME,
                self.root / "generic-build",
                command_runner=self._fake_dotnet,
            )

    def test_verifier_rejects_wrong_tree_wrong_dll_and_tampering(self) -> None:
        frozen = self._freeze_release()
        output = self.root / "build"
        result = build.build_frozen_candidate(
            frozen / freeze.MANIFEST_NAME,
            output,
            command_runner=self._fake_dotnet,
        )
        manifest_path = output / build.BUILD_MANIFEST_NAME

        with self.assertRaisesRegex(
            build.CandidateBuildError, "source tree mismatch"
        ):
            build.verify_candidate_build_manifest(
                manifest_path, expected_tree_hash="wrong-tree")
        with self.assertRaisesRegex(
            build.CandidateBuildError, "Release DLL mismatch"
        ):
            build.verify_candidate_build_manifest(
                manifest_path,
                expected_release_dll_sha256="sha256:" + "0" * 64,
            )

        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        release_dll = (
            output / manifest["artifacts"]["Release"]["dll"]["path"])
        release_dll.write_bytes(release_dll.read_bytes() + b"tamper")
        with self.assertRaisesRegex(
            build.CandidateBuildError, "SHA-256/size mismatch"
        ):
            build.verify_candidate_build_manifest(manifest_path)

    def test_verifier_rejects_tampered_build_manifest(self) -> None:
        frozen = self._freeze_release()
        output = self.root / "build"
        build.build_frozen_candidate(
            frozen / freeze.MANIFEST_NAME,
            output,
            command_runner=self._fake_dotnet,
        )
        manifest_path = output / build.BUILD_MANIFEST_NAME
        manifest_path.write_bytes(
            manifest_path.read_bytes().replace(
                b'"kind":"oni-together-frozen-candidate-build"',
                b'"kind":"tampered-frozen-candidate-build"',
            ))
        with self.assertRaisesRegex(
            build.CandidateBuildError, "manifest SHA-256 mismatch"
        ):
            build.verify_candidate_build_manifest(manifest_path)

    def test_verifier_rejects_tampered_frozen_release_audit(self) -> None:
        frozen = self._freeze_release()
        output = self.root / "build"
        build.build_frozen_candidate(
            frozen / freeze.MANIFEST_NAME,
            output,
            command_runner=self._fake_dotnet,
        )
        manifest_path = output / build.BUILD_MANIFEST_NAME
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        audit_result = output / manifest["releaseAudit"]["result"]["path"]
        audit_result.write_bytes(audit_result.read_bytes() + b" ")
        with self.assertRaisesRegex(
            build.CandidateBuildError, "SHA-256/size mismatch"
        ):
            build.verify_candidate_build_manifest(manifest_path)

    def test_failed_or_malformed_release_audit_is_never_published(self) -> None:
        frozen = self._freeze_release()
        for index, payload in enumerate((
            b'{"success":false}\n',
            b'not-json\n',
        )):
            output = self.root / f"failed-audit-{index}"

            def runner(
                command: list[str] | tuple[str, ...],
                cwd: Path,
                environment: dict[str, str],
                *,
                audit_payload: bytes = payload,
            ) -> bytes:
                if (
                    len(command) > 2
                    and str(command[1]).endswith(
                        build.RELEASE_AUDIT_ENTRYPOINT)
                    and command[2] == "release-audit"
                ):
                    return audit_payload
                return self._fake_dotnet(command, cwd, environment)

            with self.assertRaises(build.CandidateBuildError):
                build.build_frozen_candidate(
                    frozen / freeze.MANIFEST_NAME,
                    output,
                    command_runner=runner,
                )
            self.assertFalse(output.exists())

    def test_release_audit_result_contract_is_exact_and_fail_closed(self) -> None:
        valid = build.valid_release_audit_result()
        payload = build._canonical_json(valid)
        self.assertEqual(valid, build._validate_release_audit_result(payload))

        for label, adversarial in self._adversarial_audit_results():
            with self.subTest(label=label):
                with self.assertRaises(build.CandidateBuildError):
                    build._validate_release_audit_result(
                        build._canonical_json(adversarial))

    def test_verifier_rejects_semantically_rebound_audit_results(self) -> None:
        frozen = self._freeze_release()
        output = self.root / "semantic-audit-results"
        build.build_frozen_candidate(
            frozen / freeze.MANIFEST_NAME,
            output,
            command_runner=self._fake_dotnet,
        )
        manifest_path = output / build.BUILD_MANIFEST_NAME
        original = json.loads(manifest_path.read_text(encoding="utf-8"))
        audit_relative = original["releaseAudit"]["result"]["path"]
        audit_path = output / audit_relative

        for label, adversarial in self._adversarial_audit_results():
            with self.subTest(label=label):
                audit_payload = build._canonical_json(adversarial)
                audit_path.write_bytes(audit_payload)
                changed = self._json_clone(original)
                changed_record = changed["releaseAudit"]["result"]
                changed_record["sha256"] = (
                    "sha256:" + hashlib.sha256(audit_payload).hexdigest())
                changed_record["size"] = len(audit_payload)
                self._write_build_manifest(manifest_path, changed)
                with self.assertRaises(build.CandidateBuildError):
                    build.verify_candidate_build_manifest(manifest_path)

    def test_verifier_rejects_semantic_release_audit_rebinding(self) -> None:
        frozen = self._freeze_release()
        output = self.root / "build"
        build.build_frozen_candidate(
            frozen / freeze.MANIFEST_NAME,
            output,
            command_runner=self._fake_dotnet,
        )
        manifest_path = output / build.BUILD_MANIFEST_NAME
        original = json.loads(manifest_path.read_text(encoding="utf-8"))

        changed_tree = json.loads(json.dumps(original))
        changed_tree["releaseAudit"]["sourceTreeHash"] = "wrong-tree"
        self._write_build_manifest(manifest_path, changed_tree)
        with self.assertRaisesRegex(
            build.CandidateBuildError, "source-tree binding"
        ):
            build.verify_candidate_build_manifest(manifest_path)

        changed_dll = json.loads(json.dumps(original))
        changed_dll["releaseAudit"]["targetReleaseDllSha256"] = (
            "sha256:" + "0" * 64
        )
        self._write_build_manifest(manifest_path, changed_dll)
        with self.assertRaisesRegex(
            build.CandidateBuildError, "wrong Release DLL"
        ):
            build.verify_candidate_build_manifest(manifest_path)

    def test_release_audit_cannot_mutate_tree_bound_package_inputs(self) -> None:
        frozen = self._freeze_release()
        output = self.root / "mutating-audit"

        def runner(
            command: list[str] | tuple[str, ...],
            cwd: Path,
            environment: dict[str, str],
        ) -> bytes:
            if (
                len(command) > 2
                and str(command[1]).endswith(
                    build.RELEASE_AUDIT_ENTRYPOINT)
                and command[2] == "release-audit"
            ):
                target = cwd / build.WORKSHOP_VALIDATION_INPUTS[1][0]
                target.write_text("mutated after audit\n", encoding="utf-8")
                return build._canonical_json(
                    build.valid_release_audit_result())
            return self._fake_dotnet(command, cwd, environment)

        with self.assertRaisesRegex(
            build.CandidateBuildError, "changed frozen candidate source"
        ):
            build.build_frozen_candidate(
                frozen / freeze.MANIFEST_NAME,
                output,
                command_runner=runner,
            )
        self.assertFalse(output.exists())

    def test_missing_or_symlinked_workshop_input_fails_before_commands(self) -> None:
        required = Path(build.WORKSHOP_STAGE_INPUTS[0][0])
        (self.repo / required).unlink()
        missing = self._freeze_release()
        command_count = 0

        def count_commands(
            command: list[str] | tuple[str, ...],
            cwd: Path,
            environment: dict[str, str],
        ) -> bytes:
            nonlocal command_count
            command_count += 1
            return self._fake_dotnet(command, cwd, environment)

        with self.assertRaisesRegex(
            build.CandidateBuildError, "regular tree-bound blob"
        ):
            build.build_frozen_candidate(
                missing / freeze.MANIFEST_NAME,
                self.root / "missing-static-input",
                command_runner=count_commands,
            )
        self.assertEqual(0, command_count)

        substitute = self.repo / required.parent / "substitute"
        substitute.write_text("substitute\n", encoding="utf-8")
        (self.repo / required).symlink_to("substitute")
        symlinked = self._freeze_release()
        with self.assertRaisesRegex(
            build.CandidateBuildError, "regular tree-bound blob"
        ):
            build.build_frozen_candidate(
                symlinked / freeze.MANIFEST_NAME,
                self.root / "symlinked-static-input",
                command_runner=count_commands,
            )
        self.assertEqual(0, command_count)

    def test_manifest_swap_after_digest_uses_verified_snapshot(self) -> None:
        frozen = self._freeze_release()
        output = self.root / "build"
        result = build.build_frozen_candidate(
            frozen / freeze.MANIFEST_NAME,
            output,
            command_runner=self._fake_dotnet,
        )
        manifest_path = output / build.BUILD_MANIFEST_NAME
        original_verify = build._verify_digest_sidecar

        def verify_then_swap(
            path: Path,
            sidecar_name: str,
            expected_name: str,
            payload: bytes,
        ) -> None:
            original_verify(path, sidecar_name, expected_name, payload)
            changed = json.loads(payload.decode("utf-8"))
            changed["source"]["treeHash"] = "swapped-after-digest"
            path.write_text(json.dumps(changed), encoding="utf-8")

        with mock.patch.object(
            build, "_verify_digest_sidecar", verify_then_swap
        ):
            verified = build.verify_candidate_build_manifest(manifest_path)
        self.assertEqual(
            result["treeHash"], verified["source"]["treeHash"])

    def test_audit_result_swap_after_hash_uses_verified_snapshot(self) -> None:
        frozen = self._freeze_release()
        output = self.root / "build"
        build.build_frozen_candidate(
            frozen / freeze.MANIFEST_NAME,
            output,
            command_runner=self._fake_dotnet,
        )
        manifest_path = output / build.BUILD_MANIFEST_NAME
        original_read = build._read_verified_file_record

        def read_then_swap(
            root: Path,
            value: object,
            label: str,
        ) -> bytes:
            payload = original_read(root, value, label)
            if label == "releaseAudit.result":
                assert isinstance(value, dict)
                (root / str(value["path"])).write_text(
                    '{"success":false}\n', encoding="utf-8")
            return payload

        with mock.patch.object(
            build, "_read_verified_file_record", read_then_swap
        ):
            verified = build.verify_candidate_build_manifest(manifest_path)
        self.assertTrue(verified["releaseAudit"])

    def test_candidate_record_symlink_escape_is_rejected(self) -> None:
        frozen = self._freeze_release()
        output = self.root / "build"
        build.build_frozen_candidate(
            frozen / freeze.MANIFEST_NAME,
            output,
            command_runner=self._fake_dotnet,
        )
        manifest_path = output / build.BUILD_MANIFEST_NAME
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        preview = output / manifest["preview"]["path"]
        external = self.root / "external-preview"
        external.write_bytes(preview.read_bytes())
        preview.unlink()
        preview.symlink_to(external)
        with self.assertRaisesRegex(
            build.CandidateBuildError, "traverses a symlink"
        ):
            build.verify_candidate_build_manifest(manifest_path)

    def test_archive_extractor_rejects_unsafe_and_duplicate_paths(self) -> None:
        cases = ("../escape", "a/../escape", "/absolute")
        for index, raw_path in enumerate(cases):
            archive_path = self.root / f"unsafe-{index}.tar"
            with tarfile.open(archive_path, mode="w:") as archive:
                info = tarfile.TarInfo(raw_path)
                info.size = 1
                archive.addfile(info, io.BytesIO(b"x"))
            with self.assertRaisesRegex(
                build.CandidateBuildError, "escapes workspace"
            ):
                build._extract_verified_archive(
                    archive_path,
                    self.root / f"unsafe-output-{index}",
                    [{"path": raw_path, "mode": "100644"}],
                )

        duplicate_archive = self.root / "duplicate.tar"
        with tarfile.open(duplicate_archive, mode="w:") as archive:
            for payload in (b"a", b"b"):
                info = tarfile.TarInfo("duplicate")
                info.size = 1
                archive.addfile(info, io.BytesIO(payload))
        with self.assertRaisesRegex(
            build.CandidateBuildError, "duplicate path"
        ):
            build._extract_verified_archive(
                duplicate_archive,
                self.root / "duplicate-output",
                [{"path": "duplicate", "mode": "100644"}],
            )

        symlink_archive = self.root / "symlink-parent.tar"
        with tarfile.open(symlink_archive, mode="w:") as archive:
            link = tarfile.TarInfo("link")
            link.type = tarfile.SYMTYPE
            link.linkname = "target"
            archive.addfile(link)
            nested = tarfile.TarInfo("link/nested")
            nested.size = 1
            archive.addfile(nested, io.BytesIO(b"x"))
        with self.assertRaisesRegex(
            build.CandidateBuildError, "traverses a symlink"
        ):
            build._extract_verified_archive(
                symlink_archive,
                self.root / "symlink-parent-output",
                [
                    {"path": "link", "mode": "120000"},
                    {"path": "link/nested", "mode": "100644"},
                ],
            )

    def test_build_rejects_output_inside_source_evidence_before_commands(
        self,
    ) -> None:
        frozen = self._freeze_release()
        manifest_path = frozen / freeze.MANIFEST_NAME
        evidence_before = {
            name: (frozen / name).read_bytes()
            for name in (
                freeze.MANIFEST_NAME,
                freeze.MANIFEST_DIGEST_NAME,
                freeze.ARCHIVE_NAME,
            )
        }
        external = self.root / "external-output"
        external.mkdir()
        outward = frozen / "outward"
        outward.symlink_to(external, target_is_directory=True)
        frozen_alias = self.root / "frozen-alias"
        frozen_alias.symlink_to(frozen, target_is_directory=True)
        frozen_subdir = frozen / "subdir"
        frozen_subdir.mkdir()
        subdir_alias = self.root / "frozen-subdir-alias"
        subdir_alias.symlink_to(
            frozen_subdir, target_is_directory=True)

        cases = (
            (
                "direct descendant",
                manifest_path,
                frozen / "new-parent" / "build",
                frozen / "new-parent" / "build",
            ),
            (
                "resolved manifest alias",
                frozen_alias / freeze.MANIFEST_NAME,
                frozen / "aliased-evidence-build",
                frozen / "aliased-evidence-build",
            ),
            (
                "lexical descendant through outward symlink",
                manifest_path,
                outward / "build",
                external / "build",
            ),
            (
                "resolved symlink dotdot descendant",
                manifest_path,
                subdir_alias / ".." / "dotdot-build",
                frozen / "dotdot-build",
            ),
        )
        command_count = 0

        def count_commands(
            command: list[str] | tuple[str, ...],
            cwd: Path,
            environment: dict[str, str],
        ) -> bytes:
            nonlocal command_count
            command_count += 1
            return self._fake_dotnet(command, cwd, environment)

        for label, source_manifest, output, actual_target in cases:
            with self.subTest(label=label):
                with self.assertRaisesRegex(
                    build.CandidateBuildError,
                    "must be outside frozen source evidence directory",
                ):
                    build.build_frozen_candidate(
                        source_manifest,
                        output,
                        command_runner=count_commands,
                    )
                self.assertFalse(actual_target.exists())

        self.assertEqual(0, command_count)
        self.assertEqual(
            evidence_before,
            {
                name: (frozen / name).read_bytes()
                for name in evidence_before
            },
        )

    def test_build_rejects_source_evidence_temp_root_before_writes(
        self,
    ) -> None:
        frozen = self._freeze_release()
        sentinel = frozen / "sentinel"
        sentinel.write_text("preserve\n", encoding="utf-8")
        frozen_alias = self.root / "frozen-alias"
        frozen_alias.symlink_to(frozen, target_is_directory=True)
        cases = (
            (
                "evidence root",
                frozen,
                frozen,
            ),
            (
                "direct descendant",
                frozen / "new-temp-parent" / "scratch",
                frozen / "new-temp-parent" / "scratch",
            ),
            (
                "resolved symlink descendant",
                frozen_alias / "aliased-temp",
                frozen / "aliased-temp",
            ),
        )
        command_count = 0

        def count_commands(
            command: list[str] | tuple[str, ...],
            cwd: Path,
            environment: dict[str, str],
        ) -> bytes:
            nonlocal command_count
            command_count += 1
            return self._fake_dotnet(command, cwd, environment)

        for index, (label, temp_root, actual_target) in enumerate(cases):
            output_parent = self.root / f"uncreated-build-output-{index}"
            with self.subTest(label=label):
                with self.assertRaisesRegex(
                    build.CandidateBuildError,
                    "must be outside frozen source evidence directory",
                ):
                    build.build_frozen_candidate(
                        frozen / freeze.MANIFEST_NAME,
                        output_parent / "candidate",
                        temp_root=temp_root,
                        command_runner=count_commands,
                    )
                if actual_target != frozen:
                    self.assertFalse(actual_target.exists())
                self.assertFalse(output_parent.exists())
                self.assertEqual(
                    "preserve\n",
                    sentinel.read_text(encoding="utf-8"),
                )
        self.assertEqual(0, command_count)

    def test_build_publication_never_replaces_late_or_broken_targets(self) -> None:
        frozen = self._freeze_release()
        broken = self.root / "broken-output"
        broken.symlink_to(self.root / "missing-target")
        with self.assertRaisesRegex(
            build.CandidateBuildError, "already exists"
        ):
            build.build_frozen_candidate(
                frozen / freeze.MANIFEST_NAME,
                broken,
                command_runner=self._fake_dotnet,
            )
        self.assertTrue(broken.is_symlink())

        late = self.root / "late-output"
        real_publish = freeze._publish_directory_no_replace

        def create_target_then_publish(
            staging: Path,
            destination: Path,
        ) -> None:
            destination.mkdir()
            (destination / "sentinel").write_text(
                "preserve\n", encoding="utf-8")
            real_publish(staging, destination)

        with mock.patch.object(
            freeze,
            "_publish_directory_no_replace",
            create_target_then_publish,
        ):
            with self.assertRaisesRegex(
                build.CandidateBuildError, "already exists"
            ):
                build.build_frozen_candidate(
                    frozen / freeze.MANIFEST_NAME,
                    late,
                    command_runner=self._fake_dotnet,
                )
        self.assertEqual(
            "preserve\n",
            (late / "sentinel").read_text(encoding="utf-8"),
        )
        self.assertEqual(["sentinel"], [path.name for path in late.iterdir()])

    def _freeze_release(self) -> Path:
        output = self.root / (
            "freeze-" + str(len(list(self.root.glob("freeze-*")))))
        with mock.patch.object(
            freeze,
            "_capture_release_inputs",
            side_effect=self._synthetic_release_capture,
        ):
            freeze.freeze_release_candidate(
                self.repo,
                output,
                game_libs=self.game_libs,
                publicized_assemblies=self.publicized,
            )
        return output

    def _synthetic_release_capture(self, *arguments, **keywords):
        return FreezeWorktreeCandidateTests._synthetic_release_capture(
            self, *arguments, **keywords)

    def _fake_dotnet(
        self,
        command: list[str] | tuple[str, ...],
        cwd: Path,
        environment: dict[str, str],
    ) -> bytes:
        self.assertIn("DOTNET_CLI_HOME", environment)
        self.assertIn("NUGET_PACKAGES", environment)
        if command[-1] == "--version":
            return b"9.9.9-test\n"
        if command[1] == "build":
            self.assertIn("--property:RestoreLockedMode=true", command)
            project = command[2]
            configuration = command[
                command.index("--configuration") + 1]
            if project == "ONI_Together/ONI_Together.csproj":
                self.assertIn("--property:DoNotBuildAsMod=true", command)
                output = (
                    cwd / "ONI_Together" / "bin" / configuration
                    / "netstandard2.1"
                )
                output.mkdir(parents=True)
                (output / "ONI_Together.dll").write_bytes(
                    f"dll:{configuration}".encode("ascii"))
                (output / "mod.yaml").write_text(
                    "staticID: ONI_Together\n", encoding="utf-8")
                (output / "mod_info.yaml").write_text(
                    "version: 1.10.13\n", encoding="utf-8")
            else:
                self.assertEqual(build.RELEASE_AUDIT_PROJECT, project)
                self.assertIn("--property:DoNotBuildAsMod=true", command)
                self.assertTrue(any(
                    argument.startswith("--property:GameLibsFolder=")
                    for argument in command
                ))
                output = (
                    cwd / "ONI_Together.HeadlessTests" / "bin"
                    / "Release" / "net8.0"
                )
                output.mkdir(parents=True)
                (output / build.RELEASE_AUDIT_ENTRYPOINT).write_bytes(
                    b"frozen audit runner")
            return f"built {configuration}\n".encode("ascii")
        self.assertTrue(
            str(command[1]).endswith(build.RELEASE_AUDIT_ENTRYPOINT))
        self.assertEqual("release-audit", command[2])
        self.assertEqual("--assembly", command[3])
        self.assertTrue(Path(command[4]).is_file())
        self.assertEqual("--marker-file", command[5])
        self.assertTrue(Path(command[6]).is_file())
        self.assertEqual(
            "release_forbidden_markers.txt", Path(command[6]).name)
        self.assertEqual("--managed-dir", command[7])
        self.assertTrue(Path(command[8]).is_dir())
        self.assertEqual("--dependency-set-digest", command[9])
        self.assertEqual("sha256:" + "1" * 64, command[10])
        self.assertIn(
            "artifacts/Release/ONI_Together.dll",
            Path(command[4]).as_posix(),
        )
        result = build.valid_release_audit_result()
        marker_file = cwd / "scripts" / "release_forbidden_markers.txt"
        result["forbiddenMarkerSetSha256"] = (
            "sha256:" + hashlib.sha256(marker_file.read_bytes()).hexdigest()
        )
        return build._canonical_json(result)

    @staticmethod
    def _adversarial_audit_results() -> list[tuple[str, dict[str, object]]]:
        valid = build.valid_release_audit_result()
        cases: list[tuple[str, dict[str, object]]] = []

        missing = BuildFrozenCandidateTests._json_clone(valid)
        missing.pop("kind")
        cases.append(("missing-key", missing))

        extra = BuildFrozenCandidateTests._json_clone(valid)
        extra["unexpectedSchemaField"] = True
        cases.append(("extra-key", extra))

        wrong_schema = BuildFrozenCandidateTests._json_clone(valid)
        wrong_schema["schemaVersion"] = 1
        cases.append(("wrong-result-schema", wrong_schema))

        wrong_kind = BuildFrozenCandidateTests._json_clone(valid)
        wrong_kind["kind"] = "wrong-release-audit-result"
        cases.append(("wrong-kind", wrong_kind))

        numeric_success = BuildFrozenCandidateTests._json_clone(valid)
        numeric_success["success"] = 1
        cases.append(("numeric-success", numeric_success))

        for version in ("1.10.0.0", "1.10.1.0", "1.10.2.0", "1.10.3.0", "1.10.4.0", "1.10.5.0", "1.10.6.0", "1.10.7.0", "1.10.8.0", "1.10.9.0", "1.10.10.0", "1.10.11.0", "1.10.12.0", "1.10.8", "1.10.9", "1.10.10", "1.10.11", "1.10.12", "1.10.13", "", None, 1111):
            wrong_version = BuildFrozenCandidateTests._json_clone(valid)
            wrong_version["assemblyVersion"] = version
            cases.append((f"wrong-assembly-version-{version!r}", wrong_version))

        for field in (
            "missingManifestTypes",
            "legacyPacketTypes",
            "nonEmbeddedResources",
            "forbiddenReleaseTypes",
            "forbiddenStringArtifacts",
            "forbiddenReleaseSymbols",
        ):
            violation = BuildFrozenCandidateTests._json_clone(valid)
            violation[field] = ["forbidden"]
            cases.append((f"nonempty-{field}", violation))

        mismatched_manifest = BuildFrozenCandidateTests._json_clone(valid)
        mismatched_manifest["matchedManifestTypes"] = []
        cases.append(("mismatched-manifest", mismatched_manifest))

        bad_marker_hash = BuildFrozenCandidateTests._json_clone(valid)
        bad_marker_hash["forbiddenMarkerSetSha256"] = "wrong"
        cases.append(("invalid-marker-hash", bad_marker_hash))
        return cases

    @staticmethod
    def _json_clone(value: object) -> object:
        return json.loads(json.dumps(value))

    def _write_release_contract(self) -> None:
        source_root = Path(__file__).resolve().parents[1]
        for name in ("Directory.Build.props", "Directory.Build.targets"):
            self._write(
                name,
                (source_root / name).read_text(encoding="utf-8"),
            )
        self._write(
            "scripts/release_forbidden_markers.txt",
            (source_root / "scripts" / "release_forbidden_markers.txt")
                .read_text(encoding="utf-8"),
        )

    def _write(self, relative: str, value: str) -> None:
        path = self.repo / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(value, encoding="utf-8")

    def _git(self, *arguments: str) -> str:
        return subprocess.run(
            ["git", "-C", str(self.repo), *arguments],
            check=True,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
        ).stdout.strip()

    @staticmethod
    def _sha256(path: Path) -> str:
        return "sha256:" + hashlib.sha256(path.read_bytes()).hexdigest()

    @staticmethod
    def _write_build_manifest(path: Path, value: object) -> None:
        path.write_text(
            json.dumps(
                value,
                ensure_ascii=True,
                sort_keys=True,
                separators=(",", ":"),
            ) + "\n",
            encoding="utf-8",
        )
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        (path.parent / build.BUILD_MANIFEST_DIGEST_NAME).write_text(
            f"{digest}  {build.BUILD_MANIFEST_NAME}\n",
            encoding="ascii",
        )


if __name__ == "__main__":
    unittest.main()
