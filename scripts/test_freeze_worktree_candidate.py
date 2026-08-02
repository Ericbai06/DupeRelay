from __future__ import annotations

import hashlib
import io
import json
import os
from pathlib import Path
import shutil
import subprocess
import tarfile
import tempfile
import unittest
from unittest import mock

from scripts import freeze_worktree_candidate as freeze


class FreezeWorktreeCandidateTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory(
            prefix="freeze-candidate-tests-")
        self.root = Path(self.temporary.name)
        self.repo = self.root / "repo"
        self.repo.mkdir()
        self._git("init", "--quiet")
        self._git("config", "user.name", "Candidate Tests")
        self._git("config", "user.email", "candidate@example.invalid")
        self._write(".gitignore", "ignored.txt\n")
        self._write("tracked.txt", "committed\n")
        self._write("delete.txt", "delete me\n")
        self._write("unchanged.txt", "unchanged\n")
        self._write_release_contract()
        self._git("add", "-A")
        self._git("commit", "--quiet", "-m", "base")

    def tearDown(self) -> None:
        self.temporary.cleanup()

    def test_freeze_captures_worktree_and_preserves_real_staged_state(self) -> None:
        self._write("tracked.txt", "staged\n")
        self._git("add", "tracked.txt")
        staged_content = self._git_bytes("show", ":tracked.txt")
        self._write("tracked.txt", "worktree\n")
        self._write("new.txt", "new file\n")
        (self.repo / "delete.txt").unlink()
        self._write("ignored.txt", "must stay ignored\n")
        tool_lock = self.root / "packages.lock.json"
        external_dll = self.root / "Assembly-CSharp.dll"
        tool_lock.write_bytes(b'{"locked":true}\n')
        external_dll.write_bytes(b"external-dll")

        index_before = self._index_digest()
        refs_before = self._git("show-ref")
        objects_before = self._real_object_snapshot()
        scratch = self.root / "scratch"
        scratch.mkdir()
        output = self.root / "candidate"

        result = freeze.freeze_worktree_candidate(
            self.repo,
            output,
            tool_locks=(("packages.lock.json", tool_lock),),
            external_dlls=(("Assembly-CSharp.dll", external_dll),),
            temp_root=scratch,
        )

        self.assertEqual(index_before, self._index_digest())
        self.assertEqual(staged_content, self._git_bytes("show", ":tracked.txt"))
        self.assertEqual(refs_before, self._git("show-ref"))
        self.assertEqual(objects_before, self._real_object_snapshot())
        self.assertEqual([], list(scratch.iterdir()))
        self.assertEqual("worktree\n",
                         (self.repo / "tracked.txt").read_text())
        self.assertEqual("must stay ignored\n",
                         (self.repo / "ignored.txt").read_text())

        manifest = self._manifest(output)
        self.assertEqual(freeze.MANIFEST_KIND, manifest["kind"])
        self.assertEqual(result["treeHash"], manifest["treeHash"])
        self.assertEqual(manifest["treeHashFirst"],
                         manifest["treeHashSecond"])
        self.assertEqual(manifest["treeHash"],
                         manifest["canonicalIdentity"]["value"])
        self.assertTrue(
            manifest["identityPolicy"]["treeHashIsCanonical"])
        changes = {
            item["path"]: item["status"] for item in manifest["changes"]}
        self.assertEqual("M", changes["tracked.txt"])
        self.assertEqual("A", changes["new.txt"])
        self.assertEqual("D", changes["delete.txt"])
        self.assertNotIn("ignored.txt", changes)
        files = {
            item["path"]: item for item in manifest["candidateFiles"]}
        self.assertEqual("M", files["tracked.txt"]["status"])
        self.assertEqual("A", files["new.txt"]["status"])
        self.assertNotIn("delete.txt", files)
        self.assertNotIn("ignored.txt", files)
        self.assertEqual(
            {"name", "sha256", "size"},
            set(manifest["inputs"]["toolLocks"][0]),
        )
        self.assertNotIn(str(tool_lock),
                         json.dumps(manifest["inputs"]))
        self.assertEqual(
            self._sha256(tool_lock),
            manifest["inputs"]["toolLocks"][0]["sha256"],
        )
        self.assertEqual(
            self._sha256(external_dll),
            manifest["inputs"]["externalDlls"][0]["sha256"],
        )

        archive = output / freeze.ARCHIVE_NAME
        self.assertEqual("worktree\n",
                         self._tar_bytes(archive, "tracked.txt").decode())
        self.assertEqual(b"new file\n", self._tar_bytes(archive, "new.txt"))
        self.assertNotIn("delete.txt", self._tar_names(archive))
        self.assertNotIn("ignored.txt", self._tar_names(archive))
        self.assertEqual(
            manifest["treeHash"],
            freeze.verify_candidate_archive(
                output / freeze.MANIFEST_NAME,
                temp_root=scratch,
            ),
        )
        sidecar = (output / freeze.MANIFEST_DIGEST_NAME).read_text(
            encoding="ascii").split()[0]
        self.assertEqual(
            self._sha256(output / freeze.MANIFEST_NAME).removeprefix(
                "sha256:"),
            sidecar,
        )

    def test_two_freezes_have_stable_tree_archive_and_manifest(self) -> None:
        self._write("tracked.txt", "changed\n")
        self._write("new.txt", "new\n")
        scratch = self.root / "scratch"
        scratch.mkdir()

        first = freeze.freeze_worktree_candidate(
            self.repo, self.root / "first", temp_root=scratch)
        second = freeze.freeze_worktree_candidate(
            self.repo, self.root / "second", temp_root=scratch)
        first_manifest = self._manifest(self.root / "first")
        second_manifest = self._manifest(self.root / "second")

        self.assertEqual(first["treeHash"], second["treeHash"])
        self.assertEqual(first["treeHash"], first["treeHashFirst"])
        self.assertEqual(first["treeHashFirst"], first["treeHashSecond"])
        self.assertEqual(second["treeHashFirst"], second["treeHashSecond"])
        self.assertEqual(first["archiveSha256"],
                         second["archiveSha256"])
        self.assertEqual(first["manifestSha256"],
                         second["manifestSha256"])
        self.assertEqual(first_manifest, second_manifest)
        with tarfile.open(
            self.root / "first" / freeze.ARCHIVE_NAME,
            mode="r:",
        ) as archive:
            self.assertEqual(
                0, max(member.mtime for member in archive.getmembers()))
        self.assertEqual([], list(scratch.iterdir()))

    def test_verifier_rejects_tampered_archive(self) -> None:
        output = self.root / "candidate"
        freeze.freeze_worktree_candidate(self.repo, output)
        archive = output / freeze.ARCHIVE_NAME
        payload = bytearray(archive.read_bytes())
        payload[len(payload) // 2] ^= 0x01
        archive.write_bytes(payload)

        with self.assertRaisesRegex(
            freeze.CandidateFreezeError, "archive SHA-256 mismatch"
        ):
            freeze.verify_candidate_archive(
                output / freeze.MANIFEST_NAME)

    def test_verifier_rejects_tampered_or_unbound_manifest(self) -> None:
        output = self.root / "candidate"
        freeze.freeze_worktree_candidate(self.repo, output)
        manifest = output / freeze.MANIFEST_NAME
        original = manifest.read_bytes()
        manifest.write_bytes(original.replace(
            b'"schemaVersion":2', b'"schemaVersion":1'))

        with self.assertRaisesRegex(
            freeze.CandidateFreezeError, "manifest SHA-256 mismatch"
        ):
            freeze.verify_candidate_archive(manifest)

        manifest.write_bytes(original)
        (output / freeze.MANIFEST_DIGEST_NAME).unlink()
        with self.assertRaisesRegex(
            freeze.CandidateFreezeError,
            "manifest digest is unavailable",
        ):
            freeze.verify_candidate_archive(manifest)

    def test_verifier_rejects_resigned_semantic_manifest_tampering(self) -> None:
        output = self.root / "candidate"
        freeze.freeze_worktree_candidate(self.repo, output)
        original = self._manifest(output)
        first_path = original["candidateFiles"][0]["path"]
        cases = (
            (
                "schema",
                lambda value: value.__setitem__("schemaVersion", 1),
                "schema/kind",
            ),
            (
                "kind",
                lambda value: value.__setitem__("kind", "wrong-kind"),
                "schema/kind",
            ),
            (
                "unknown-top-level",
                lambda value: value.__setitem__("unsignedExtension", {}),
                "top-level fields",
            ),
            (
                "canonical-identity",
                lambda value: value["canonicalIdentity"].__setitem__(
                    "value", value["baseHead"]),
                "canonical identity",
            ),
            (
                "tree-capture-pair",
                lambda value: value.__setitem__(
                    "treeHashSecond", "0" * len(value["treeHash"])),
                "tree capture pair",
            ),
            (
                "archive-path",
                lambda value: value["archive"].__setitem__(
                    "path", "../candidate.tar"),
                "archive metadata",
            ),
            (
                "archive-format",
                lambda value: value["archive"].__setitem__(
                    "format", "tar.gz"),
                "archive metadata",
            ),
            (
                "archive-mtime",
                lambda value: value["archive"].__setitem__(
                    "normalizedMtime", 1),
                "archive metadata",
            ),
            (
                "archive-size",
                lambda value: value["archive"].__setitem__(
                    "size", value["archive"]["size"] + 1),
                "archive size mismatch",
            ),
            (
                "candidate-path",
                lambda value: value["candidateFiles"][0].__setitem__(
                    "path", f"../{first_path}"),
                "file identity",
            ),
        )
        for name, mutate, expected_error in cases:
            with self.subTest(name=name):
                value = json.loads(json.dumps(original))
                mutate(value)
                self._write_signed_manifest(output, value)
                with self.assertRaisesRegex(
                    freeze.CandidateFreezeError, expected_error
                ):
                    freeze.verify_candidate_archive(
                        output / freeze.MANIFEST_NAME)

    def test_manifest_swap_after_signature_check_uses_same_bytes(self) -> None:
        first = self.root / "first"
        second = self.root / "second"
        freeze.freeze_worktree_candidate(self.repo, first)
        first_tree = self._manifest(first)["treeHash"]
        self._write("tracked.txt", "different candidate\n")
        freeze.freeze_worktree_candidate(self.repo, second)
        self.assertNotEqual(first_tree, self._manifest(second)["treeHash"])

        real_json_loads = json.loads
        swapped = False

        def swap_then_parse(payload, *args, **kwargs):
            nonlocal swapped
            if not swapped:
                swapped = True
                shutil.copyfile(
                    second / freeze.MANIFEST_NAME,
                    first / freeze.MANIFEST_NAME,
                )
                shutil.copyfile(
                    second / freeze.MANIFEST_DIGEST_NAME,
                    first / freeze.MANIFEST_DIGEST_NAME,
                )
            return real_json_loads(payload, *args, **kwargs)

        with mock.patch.object(
            freeze.json, "loads", side_effect=swap_then_parse
        ):
            self.assertEqual(
                first_tree,
                freeze.verify_candidate_archive(
                    first / freeze.MANIFEST_NAME),
            )
        self.assertTrue(swapped)

    def test_archive_swap_after_snapshot_uses_exact_private_bytes(self) -> None:
        first = self.root / "first"
        second = self.root / "second"
        freeze.freeze_worktree_candidate(self.repo, first)
        first_tree = self._manifest(first)["treeHash"]
        self._write("tracked.txt", "different candidate\n")
        freeze.freeze_worktree_candidate(self.repo, second)

        source_archive = first / freeze.ARCHIVE_NAME
        real_verify = freeze._verify_archive_payload
        swapped = False

        def swap_then_verify(manifest, private_archive, **kwargs):
            nonlocal swapped
            self.assertNotEqual(source_archive, private_archive)
            if not swapped:
                swapped = True
                shutil.copyfile(
                    second / freeze.ARCHIVE_NAME, source_archive)
            return real_verify(manifest, private_archive, **kwargs)

        with mock.patch.object(
            freeze,
            "_verify_archive_payload",
            side_effect=swap_then_verify,
        ):
            self.assertEqual(
                first_tree,
                freeze.verify_candidate_archive(
                    first / freeze.MANIFEST_NAME),
            )
        self.assertTrue(swapped)

    def test_verifier_rejects_resigned_archive_with_unnormalized_metadata(
        self,
    ) -> None:
        output = self.root / "candidate"
        freeze.freeze_worktree_candidate(self.repo, output)
        archive_path = output / freeze.ARCHIVE_NAME
        rewritten = output / "rewritten.tar"
        with tarfile.open(archive_path, mode="r:") as source, tarfile.open(
            rewritten,
            mode="w",
            format=tarfile.PAX_FORMAT,
        ) as destination:
            for index, member in enumerate(source.getmembers()):
                extracted = source.extractfile(member)
                payload = extracted.read() if extracted is not None else None
                if index == 0:
                    member.mtime = 1
                destination.addfile(
                    member,
                    None if payload is None else io.BytesIO(payload),
                )
        os.replace(rewritten, archive_path)
        manifest = self._manifest(output)
        manifest["archive"]["sha256"] = self._sha256(archive_path)
        manifest["archive"]["size"] = archive_path.stat().st_size
        self._write_signed_manifest(output, manifest)

        with self.assertRaisesRegex(
            freeze.CandidateFreezeError,
            "metadata is not normalized",
        ):
            freeze.verify_candidate_archive(
                output / freeze.MANIFEST_NAME)

    def test_release_freeze_requires_and_binds_fixed_inputs(self) -> None:
        for relative in freeze.REQUIRED_PROJECT_LOCKS:
            self._write(relative, '{"version":1}\n')
        game_libs = self.root / "game-libs"
        publicized = self.root / "publicized"
        game_libs.mkdir()
        publicized.mkdir()
        for name in freeze.REQUIRED_GAME_DLLS:
            (game_libs / name).write_bytes(
                f"game:{name}".encode("ascii"))
        for name in freeze.REQUIRED_PUBLICIZED_DLLS:
            (publicized / name).write_bytes(
                f"publicized:{name}".encode("ascii"))

        output = self.root / "release-candidate"
        with mock.patch.object(
            freeze,
            "_capture_release_inputs",
            side_effect=self._synthetic_release_capture,
        ):
            freeze.freeze_release_candidate(
                self.repo,
                output,
                game_libs=game_libs,
                publicized_assemblies=publicized,
            )
        release_inputs = self._manifest(output)["releaseInputs"]
        self.assertEqual(
            freeze.RELEASE_PROFILE, release_inputs["profile"])
        self.assertTrue(
            release_inputs["publicizedProvenance"]["derivationVerified"])
        self.assertEqual(
            set(freeze.REQUIRED_PROJECT_LOCKS),
            {item["name"] for item in release_inputs["projectLocks"]},
        )
        self.assertEqual(
            set(freeze.REQUIRED_GAME_DLLS),
            {item["path"] for item in release_inputs["dependencySet"]["files"]},
        )
        self.assertEqual(
            set(freeze.REQUIRED_PUBLICIZED_DLLS),
            {item["path"] for item in release_inputs["publicizedDlls"]},
        )
        original_release_manifest = self._manifest(output)
        resigned = json.loads(json.dumps(original_release_manifest))
        resigned["releaseInputs"]["publicizedProvenance"][
            "derivationVerified"
        ] = False
        self._write_signed_manifest(output, resigned)
        with self.assertRaisesRegex(
            freeze.CandidateFreezeError,
            "publicized derivation provenance",
        ):
            freeze.verify_candidate_archive(
                output / freeze.MANIFEST_NAME)

        for field in ("sourceSha256", "derivedSha256"):
            with self.subTest(provenance_hash=field):
                rebound = json.loads(json.dumps(original_release_manifest))
                invocation = rebound["releaseInputs"][
                    "publicizedProvenance"
                ]["invocations"][0]
                invocation[field] = "sha256:" + "f" * 64
                if field == "derivedSha256":
                    invocation["checkedInSha256"] = invocation[field]
                self._write_signed_manifest(output, rebound)
                with self.assertRaisesRegex(
                    freeze.CandidateFreezeError,
                    "not byte-bound to its dependency records",
                ):
                    freeze.verify_candidate_archive(
                        output / freeze.MANIFEST_NAME)

        missing_game_dll = game_libs / freeze.REQUIRED_GAME_DLLS[0]
        missing_game_dll.unlink()
        with mock.patch.object(
            freeze,
            "_capture_release_inputs",
            side_effect=lambda *_args, **_kwargs: json.loads(
                json.dumps(original_release_manifest["releaseInputs"])
            ),
        ):
            with self.assertRaisesRegex(
                freeze.CandidateFreezeError,
                r"release input escapes the exact resolver root: "
                r".*/Assembly-CSharp\.dll",
            ):
                freeze.freeze_release_candidate(
                    self.repo,
                    self.root / "missing-input-candidate",
                    game_libs=game_libs,
                    publicized_assemblies=publicized,
                )

    def test_locked_publicizer_replay_is_real_and_mismatch_fails(self) -> None:
        resolver = self.root / "resolver"
        publicized = self.root / "publicized-replay"
        scratch = self.root / "publicizer-scratch"
        resolver.mkdir()
        publicized.mkdir()
        scratch.mkdir()
        for source_name, output_name in zip(
            freeze.PUBLICIZED_SOURCE_DLLS,
            freeze.REQUIRED_PUBLICIZED_DLLS,
            strict=True,
        ):
            payload = f"managed:{source_name}".encode("ascii")
            (resolver / source_name).write_bytes(payload)
            (publicized / output_name).write_bytes(payload + b":publicized")

        def run(command, **kwargs):
            del kwargs
            if freeze.PUBLICIZER_COMMAND in command and "-o" in command:
                output = Path(command[command.index("-o") + 1])
                source = Path(command[-1])
                output.write_bytes(source.read_bytes() + b":publicized")
            return b""

        with mock.patch.object(freeze, "_run_command", side_effect=run):
            provenance = freeze._replay_publicized_assemblies(
                Path(__file__).resolve().parents[1],
                resolver,
                publicized,
                "dotnet",
                scratch,
                {},
            )
            self.assertTrue(provenance["derivationVerified"])
            self.assertTrue(all(
                invocation["byteIdentical"]
                for invocation in provenance["invocations"]
            ))

            (publicized / freeze.REQUIRED_PUBLICIZED_DLLS[0]).write_bytes(
                b"mismatch")
            mismatch_scratch = self.root / "publicizer-mismatch-scratch"
            mismatch_scratch.mkdir()
            with self.assertRaisesRegex(
                freeze.CandidateFreezeError,
                "replay differs from checked-in bytes",
            ):
                freeze._replay_publicized_assemblies(
                    Path(__file__).resolve().parents[1],
                    resolver,
                    publicized,
                    "dotnet",
                    mismatch_scratch,
                    {},
                )

    def test_release_input_root_rejects_symlinked_dll(self) -> None:
        root = self.root / "resolver-root"
        outside = self.root / "outside.dll"
        root.mkdir()
        outside.write_bytes(b"outside")
        (root / "Assembly-CSharp.dll").symlink_to(outside)

        with self.assertRaisesRegex(
            freeze.CandidateFreezeError,
            "release input path contains a symlink",
        ):
            freeze._require_exact_dll_root(root)

    def test_failures_remove_temporary_indexes_objects_and_staging(self) -> None:
        scratch = self.root / "scratch"
        scratch.mkdir()
        index_before = self._index_digest()
        real_capture = freeze._capture_once
        calls = 0

        def fail_second_capture(*args, **kwargs):
            nonlocal calls
            calls += 1
            if calls == 2:
                raise freeze.CandidateFreezeError("injected second capture")
            return real_capture(*args, **kwargs)

        capture_output = self.root / "capture-failed"
        with mock.patch.object(
            freeze, "_capture_once", side_effect=fail_second_capture
        ):
            with self.assertRaisesRegex(
                freeze.CandidateFreezeError, "injected second capture"
            ):
                freeze.freeze_worktree_candidate(
                    self.repo,
                    capture_output,
                    temp_root=scratch,
                )
        self.assertFalse(capture_output.exists())
        self.assertEqual([], list(scratch.iterdir()))
        self.assertEqual(index_before, self._index_digest())

        archive_output = self.root / "archive-failed"
        with mock.patch.object(
            freeze,
            "_write_candidate_archive",
            side_effect=freeze.CandidateFreezeError(
                "injected archive failure"),
        ):
            with self.assertRaisesRegex(
                freeze.CandidateFreezeError, "injected archive failure"
            ):
                freeze.freeze_worktree_candidate(
                    self.repo,
                    archive_output,
                    temp_root=scratch,
                )
        self.assertFalse(archive_output.exists())
        self.assertEqual([], list(scratch.iterdir()))
        self.assertFalse(any(
            path.name.startswith(".archive-failed.")
            for path in self.root.iterdir()
        ))
        self.assertEqual(index_before, self._index_digest())

    def test_freeze_rejects_repository_output_before_writes(self) -> None:
        external = self.root / "external"
        external.mkdir()
        outward = self.repo / "outward"
        outward.symlink_to(external, target_is_directory=True)
        repository_alias = self.root / "repository-alias"
        repository_alias.symlink_to(
            self.repo, target_is_directory=True)
        repository_subdir = self.repo / "subdir"
        repository_subdir.mkdir()
        subdir_alias = self.root / "repository-subdir-alias"
        subdir_alias.symlink_to(
            repository_subdir, target_is_directory=True)

        cases = (
            (
                "direct descendant",
                self.repo / "new-parent" / "candidate",
                self.repo / "new-parent" / "candidate",
            ),
            (
                "resolved symlink descendant",
                repository_alias / "alias-parent" / "candidate",
                self.repo / "alias-parent" / "candidate",
            ),
            (
                "lexical descendant through outward symlink",
                outward / "candidate",
                external / "candidate",
            ),
            (
                "resolved symlink dotdot descendant",
                subdir_alias / ".." / "dotdot-candidate",
                self.repo / "dotdot-candidate",
            ),
        )
        with mock.patch.object(freeze, "_capture_once") as capture:
            for label, output, actual_target in cases:
                with self.subTest(label=label):
                    with self.assertRaisesRegex(
                        freeze.CandidateFreezeError,
                        "must be outside captured repository",
                    ):
                        freeze.freeze_worktree_candidate(
                            self.repo, output)
                    self.assertFalse(actual_target.exists())
        capture.assert_not_called()

    def test_freeze_rejects_repository_temp_root_before_writes(self) -> None:
        sentinel = self.repo / "sentinel"
        sentinel.write_text("preserve\n", encoding="utf-8")
        repository_alias = self.root / "repository-alias"
        repository_alias.symlink_to(
            self.repo, target_is_directory=True)
        cases = (
            (
                "repository root",
                self.repo,
                self.repo,
            ),
            (
                "direct descendant",
                self.repo / "new-temp-parent" / "scratch",
                self.repo / "new-temp-parent" / "scratch",
            ),
            (
                "resolved symlink descendant",
                repository_alias / "aliased-temp",
                self.repo / "aliased-temp",
            ),
        )
        with mock.patch.object(freeze, "_capture_once") as capture:
            for index, (label, temp_root, actual_target) in enumerate(cases):
                output_parent = self.root / f"uncreated-output-{index}"
                with self.subTest(label=label):
                    with self.assertRaisesRegex(
                        freeze.CandidateFreezeError,
                        "must be outside captured repository",
                    ):
                        freeze.freeze_worktree_candidate(
                            self.repo,
                            output_parent / "candidate",
                            temp_root=temp_root,
                        )
                    if actual_target != self.repo:
                        self.assertFalse(actual_target.exists())
                    self.assertFalse(output_parent.exists())
                    self.assertEqual(
                        "preserve\n",
                        sentinel.read_text(encoding="utf-8"),
                    )
        capture.assert_not_called()

    def test_publication_rejects_existing_broken_symlink(self) -> None:
        output = self.root / "candidate"
        output.symlink_to(
            self.root / "missing-target", target_is_directory=True)
        self.assertFalse(output.exists())
        self.assertTrue(os.path.lexists(output))

        with self.assertRaisesRegex(
            freeze.CandidateFreezeError, "output already exists"
        ):
            freeze.freeze_worktree_candidate(self.repo, output)
        self.assertTrue(output.is_symlink())

    def test_publication_fails_closed_on_late_empty_directory_race(
        self,
    ) -> None:
        output = self.root / "candidate"
        real_rename = freeze._rename_directory_noreplace
        attempted = False

        def create_target_then_rename(source, destination):
            nonlocal attempted
            attempted = True
            destination.mkdir()
            real_rename(source, destination)

        with mock.patch.object(
            freeze,
            "_rename_directory_noreplace",
            side_effect=create_target_then_rename,
        ):
            with self.assertRaisesRegex(
                freeze.CandidateFreezeError, "output already exists"
            ):
                freeze.freeze_worktree_candidate(self.repo, output)
        self.assertTrue(attempted)
        self.assertTrue(output.is_dir())
        self.assertEqual([], list(output.iterdir()))
        self.assertFalse(any(
            path.name.startswith(".candidate.")
            for path in self.root.iterdir()
        ))

    def test_release_allowlists_match_msbuild_and_lock_contract(self) -> None:
        repository = Path(__file__).resolve().parents[1]
        contract = freeze._derive_release_input_contract(repository)
        self.assertEqual(
            freeze.REQUIRED_PROJECT_LOCKS,
            contract["projectLocks"],
        )
        self.assertEqual(
            freeze.REQUIRED_GAME_DLLS,
            contract["gameDlls"],
        )
        self.assertEqual(
            freeze.REQUIRED_PUBLICIZED_DLLS,
            contract["publicizedDlls"],
        )
        self.assertEqual(
            freeze.PUBLICIZED_SOURCE_DLLS,
            contract["publicizedSourceDlls"],
        )
        self.assertTrue(contract["publicizedMappingDeclared"])
        self.assertTrue(contract["publicizedReplayDeclared"])

    def _synthetic_release_capture(
        self,
        repo_root: Path,
        entries,
        inputs,
        temp_root,
    ) -> dict:
        del repo_root, entries, temp_root

        def record(root: Path, name: str, stage: str, index: int) -> dict:
            path = root / name
            return {
                "path": name,
                "sha256": self._sha256(path),
                "size": path.stat().st_size,
                "assemblyIdentity": {
                    "fullName": f"Fixture{index}, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
                    "name": f"Fixture{index}",
                    "version": "1.0.0.0",
                    "culture": "neutral",
                    "publicKeyToken": "null",
                },
                "mvid": f"00000000-0000-0000-0000-{index:012d}",
                "references": [],
                "dependencies": [],
                "stagedPath": f"{stage}/{name}",
            }

        dependencies = sorted([
            record(
                inputs.resolver_root,
                name,
                freeze.RESOLVER_STAGE_DIRECTORY,
                index + 1,
            )
            for index, name in enumerate(freeze.REQUIRED_GAME_DLLS)
        ], key=lambda value: value["path"])
        publicized = sorted([
            record(
                inputs.publicized_root,
                name,
                freeze.PUBLICIZED_STAGE_DIRECTORY,
                index + 100,
            )
            for index, name in enumerate(freeze.REQUIRED_PUBLICIZED_DLLS)
        ], key=lambda value: value["path"])
        dependencies_by_path = {
            value["path"]: value for value in dependencies
        }
        publicized_by_path = {
            value["path"]: value for value in publicized
        }
        invocations = []
        for source_name, output_name in zip(
            freeze.PUBLICIZED_SOURCE_DLLS,
            freeze.REQUIRED_PUBLICIZED_DLLS,
            strict=True,
        ):
            output_digest = publicized_by_path[output_name]["sha256"]
            invocations.append({
                "sourcePath": source_name,
                "sourceSha256": dependencies_by_path[source_name]["sha256"],
                "outputPath": output_name,
                "derivedSha256": output_digest,
                "checkedInSha256": output_digest,
                "byteIdentical": True,
                "metadataIdentityByteBound": True,
                "command": ["dotnet", "tool", "run", freeze.PUBLICIZER_COMMAND],
            })
        return {
            "profile": freeze.RELEASE_PROFILE,
            "projectLocks": freeze._hash_named_inputs(inputs.project_locks),
            "resolverRoot": {
                "requestedPath": str(inputs.resolver_root),
                "resolvedPath": str(inputs.resolver_root.resolve()),
            },
            "requiredManagedFiles": list(freeze.REQUIRED_GAME_DLLS),
            "dependencySet": {
                "digest": "sha256:" + "1" * 64,
                "files": dependencies,
            },
            "publicizedRoot": {
                "requestedPath": str(inputs.publicized_root),
                "resolvedPath": str(inputs.publicized_root.resolve()),
            },
            "publicizedDlls": publicized,
            "publicizedProvenance": {
                "kind": freeze.PUBLICIZED_PROVENANCE_KIND,
                "derivationVerified": True,
                "dotnetRollForward": "Major",
                "toolManifestSha256": "sha256:" + "2" * 64,
                "packageId": freeze.PUBLICIZER_PACKAGE_ID,
                "version": "0.4.2",
                "command": freeze.PUBLICIZER_COMMAND,
                "invocations": invocations,
                "dotnetVersion": "9.9.9-test",
            },
        }

    def _write_release_contract(self) -> None:
        source_root = Path(__file__).resolve().parents[1]
        for name in ("Directory.Build.props", "Directory.Build.targets"):
            self._write(
                name,
                (source_root / name).read_text(encoding="utf-8"),
            )

    def _write(self, relative: str, value: str) -> None:
        path = self.repo / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(value, encoding="utf-8")

    def _git(self, *arguments: str) -> str:
        return self._git_bytes(*arguments).decode("utf-8").strip()

    def _git_bytes(self, *arguments: str) -> bytes:
        return subprocess.run(
            ["git", "-C", str(self.repo), *arguments],
            check=True,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
        ).stdout

    def _index_digest(self) -> str:
        index = self.repo / ".git" / "index"
        return self._sha256(index)

    def _real_object_snapshot(self) -> dict[str, str]:
        objects = self.repo / ".git" / "objects"
        return {
            path.relative_to(objects).as_posix(): self._sha256(path)
            for path in objects.rglob("*")
            if path.is_file()
        }

    @staticmethod
    def _manifest(output: Path) -> dict:
        return json.loads(
            (output / freeze.MANIFEST_NAME).read_text(encoding="utf-8"))

    @staticmethod
    def _write_signed_manifest(output: Path, value: dict) -> None:
        manifest = output / freeze.MANIFEST_NAME
        payload = freeze._canonical_json(value)
        manifest.write_bytes(payload)
        digest = hashlib.sha256(payload).hexdigest()
        (output / freeze.MANIFEST_DIGEST_NAME).write_text(
            f"{digest}  {freeze.MANIFEST_NAME}\n",
            encoding="ascii",
        )

    @staticmethod
    def _sha256(path: Path) -> str:
        return "sha256:" + hashlib.sha256(path.read_bytes()).hexdigest()

    @staticmethod
    def _tar_names(path: Path) -> set[str]:
        with tarfile.open(path, mode="r:") as archive:
            return {member.name for member in archive.getmembers()}

    @staticmethod
    def _tar_bytes(path: Path, name: str) -> bytes:
        with tarfile.open(path, mode="r:") as archive:
            extracted = archive.extractfile(name)
            if extracted is None:
                raise AssertionError(f"missing tar member {name}")
            return extracted.read()


if __name__ == "__main__":
    unittest.main()
