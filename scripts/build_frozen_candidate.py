#!/usr/bin/env python3
"""Build and bind Debug/Release artifacts from one verified frozen tree.

This tool never builds from the caller's worktree. It verifies the frozen
archive, extracts it into a temporary workspace, copies and re-hashes every
fixed external assembly, builds both configurations with DoNotBuildAsMod=true,
and atomically publishes a self-contained candidate artifact directory.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import shutil
import subprocess
import tarfile
import tempfile
from typing import Callable, Mapping, Sequence

try:
    from scripts import freeze_worktree_candidate as freeze
except ImportError:  # Direct execution: python scripts/build_frozen_candidate.py
    import freeze_worktree_candidate as freeze


BUILD_MANIFEST_NAME = "candidate-build-manifest.json"
BUILD_MANIFEST_DIGEST_NAME = "candidate-build-manifest.json.sha256"
BUILD_MANIFEST_KIND = "oni-together-frozen-candidate-build"
BUILD_MANIFEST_SCHEMA_VERSION = 4
BUILD_CONFIGURATIONS = ("Debug", "Release")
BUILD_OUTPUT_FILES = ("ONI_Together.dll", "mod.yaml", "mod_info.yaml")
RELEASE_AUDIT_PROJECT = (
    "ONI_Together.HeadlessTests/ONI_Together.HeadlessTests.csproj"
)
RELEASE_AUDIT_ENTRYPOINT = "ONI_Together.HeadlessTests.dll"
RELEASE_AUDIT_KIND = "oni-together-release-assembly-audit"
RELEASE_AUDIT_RESULT_PATH = "audit/release-assembly-audit.json"
RELEASE_AUDIT_RESULT_SCHEMA_VERSION = 4
RELEASE_AUDIT_RESULT_KIND = "oni-together-release-assembly-audit-result"
RELEASE_AUDIT_REQUIRED_PROTOCOL_VERSION = 13
RELEASE_AUDIT_RESULT_KEYS = frozenset({
    "schemaVersion",
    "kind",
    "success",
    "protocolVersion",
    "requiredProtocolVersion",
    "assemblyVersion",
    "forbiddenMarkerSetSha256",
    "requiredP13ManifestTypes",
    "p13ManifestTypes",
    "missingP13ManifestTypes",
    "legacyPacketTypes",
    "resources",
    "nonEmbeddedResources",
    "forbiddenReleaseTypes",
    "forbiddenStringArtifacts",
    "forbiddenReleaseSymbols",
    "dependencySetDigest",
    "dependencyAssemblies",
    "mergedDependencyClosureDigest",
    "mergedDependencyAssemblies",
})
SOURCE_EVIDENCE_PATHS = {
    "manifest": "source-evidence/manifest.json",
    "manifestDigest": "source-evidence/manifest.json.sha256",
    "archive": "source-evidence/candidate.tar",
}

# source path, path under the candidate directory, Workshop stage destination
WORKSHOP_STAGE_INPUTS = (
    (
        "ONI_Together/ModAssets/assets/windows/oni_mp_ui_assets",
        "workshop-inputs/stage/assets/windows/oni_mp_ui_assets",
        "assets/windows/oni_mp_ui_assets",
    ),
    (
        "ONI_Together/ModAssets/assets/mac/oni_mp_ui_assets",
        "workshop-inputs/stage/assets/mac/oni_mp_ui_assets",
        "assets/mac/oni_mp_ui_assets",
    ),
    (
        "ONI_Together/ModAssets/assets/linux/oni_mp_ui_assets",
        "workshop-inputs/stage/assets/linux/oni_mp_ui_assets",
        "assets/linux/oni_mp_ui_assets",
    ),
    (
        "ONI_Together/ModAssets/translations/de.po",
        "workshop-inputs/stage/translations/de.po",
        "translations/de.po",
    ),
    (
        "ONI_Together/ModAssets/translations/de.mo",
        "workshop-inputs/stage/translations/de.mo",
        "translations/de.mo",
    ),
    (
        "LICENSE.md",
        "workshop-inputs/stage/LICENSE.md",
        "LICENSE.md",
    ),
    (
        "THIRD_PARTY_NOTICES.md",
        "workshop-inputs/stage/THIRD_PARTY_NOTICES.md",
        "THIRD_PARTY_NOTICES.md",
    ),
)
WORKSHOP_VALIDATION_INPUTS = (
    (
        "ONI_Together/Multiplayer/Common/Protocol/CommandTypes.cs",
        "workshop-inputs/validation/P13ProtocolCompatibility.cs",
        "protocolSource",
    ),
    (
        "workshop/description.bbcode",
        "workshop-inputs/validation/description.bbcode",
        "workshopDescription",
    ),
    (
        "workshop/changenote.txt",
        "workshop-inputs/validation/changenote.txt",
        "workshopChangenote",
    ),
    (
        "scripts/release_forbidden_markers.txt",
        "workshop-inputs/validation/release_forbidden_markers.txt",
        "forbiddenMarkerSet",
    ),
)
PREVIEW_INPUT = (
    "ONI_Together/Assets/oni_online_icon.png",
    "workshop-inputs/preview/ONI_Together-workshop-preview.png",
)


class CandidateBuildError(RuntimeError):
    """Raised when the frozen candidate chain cannot be proven."""


def valid_release_audit_result() -> dict[str, object]:
    manifest_types = ["fixture.p13.Manifest"]
    return {
        "schemaVersion": RELEASE_AUDIT_RESULT_SCHEMA_VERSION,
        "kind": RELEASE_AUDIT_RESULT_KIND,
        "success": True,
        "protocolVersion": RELEASE_AUDIT_REQUIRED_PROTOCOL_VERSION,
        "requiredProtocolVersion": RELEASE_AUDIT_REQUIRED_PROTOCOL_VERSION,
        "assemblyVersion": "1.10.0.0",
        "forbiddenMarkerSetSha256": "sha256:" + "0" * 64,
        "requiredP13ManifestTypes": manifest_types,
        "p13ManifestTypes": manifest_types,
        "missingP13ManifestTypes": [],
        "legacyPacketTypes": [],
        "resources": [],
        "nonEmbeddedResources": [],
        "forbiddenReleaseTypes": [],
        "forbiddenStringArtifacts": [],
        "forbiddenReleaseSymbols": [],
        "dependencySetDigest": "sha256:" + "1" * 64,
        "dependencyAssemblies": ["fixture.dependency, Version=1.0.0.0"],
        "mergedDependencyClosureDigest": "sha256:" + "2" * 64,
        "mergedDependencyAssemblies": ["fixture.release, Version=1.0.0.0"],
    }


CommandRunner = Callable[
    [Sequence[str], Path, Mapping[str, str]], bytes
]


def build_frozen_candidate(
    freeze_manifest_path: Path,
    output_dir: Path,
    *,
    dotnet_command: str = "dotnet",
    temp_root: Path | None = None,
    command_runner: CommandRunner | None = None,
) -> dict[str, object]:
    """Build an atomically published candidate from an exact frozen archive."""
    freeze_manifest_path = freeze_manifest_path.expanduser().absolute()
    output_dir = output_dir.expanduser().absolute()
    source_evidence_dir = freeze_manifest_path.parent
    try:
        freeze._require_path_outside_directory(
            output_dir,
            source_evidence_dir,
            "candidate build output",
            "frozen source evidence directory",
        )
        if temp_root is not None:
            temp_root = temp_root.expanduser().absolute()
            freeze._require_path_outside_directory(
                temp_root,
                source_evidence_dir,
                "candidate build temporary root",
                "frozen source evidence directory",
            )
    except freeze.CandidateFreezeError as error:
        raise CandidateBuildError(str(error)) from error
    if freeze._path_lexists(output_dir):
        raise CandidateBuildError(
            f"candidate build output already exists: {output_dir}")
    if temp_root is not None:
        temp_root.mkdir(parents=True, exist_ok=True)

    parent = output_dir.parent
    parent.mkdir(parents=True, exist_ok=True)
    staging: Path | None = None
    runner = command_runner or _run_command
    try:
        with tempfile.TemporaryDirectory(
            prefix="frozen-candidate-build-", dir=temp_root
        ) as temporary:
            temporary_root = Path(temporary)
            (
                private_freeze_manifest,
                archive_path,
                manifest,
            ) = _snapshot_freeze_inputs(
                freeze_manifest_path,
                temporary_root / "freeze-input",
            )
            release_inputs = _validate_release_inputs(
                manifest.get("releaseInputs"))
            try:
                verified_tree = freeze.verify_candidate_archive(
                    private_freeze_manifest,
                    archive_path,
                    temp_root=temp_root,
                )
                freeze._verify_release_lock_payloads(
                    release_inputs, archive_path)
            except freeze.CandidateFreezeError as error:
                raise CandidateBuildError(str(error)) from error
            if verified_tree != manifest["treeHash"]:
                raise CandidateBuildError(
                    "verified archive has the wrong source tree")

            source = temporary_root / "source"
            source.mkdir()
            _extract_verified_archive(
                archive_path, source, manifest["candidateFiles"])
            _verify_extracted_candidate_files(
                source,
                manifest["candidateFiles"],
                str(manifest["objectFormat"]),
            )
            frozen_workshop_inputs = _snapshot_tree_bound_workshop_inputs(
                source,
                temporary_root / "workshop-input-snapshot",
                manifest["candidateFiles"],
                str(manifest["objectFormat"]),
            )

            copied_game_libs = temporary_root / "inputs" / "game-libs"
            copied_publicized = (
                source / "PublicisedAssembly"
            )
            _copy_staged_release_inputs(
                release_inputs["dependencySet"],
                private_freeze_manifest.parent,
                copied_game_libs,
            )
            _copy_staged_release_inputs(
                release_inputs["publicizedDlls"],
                private_freeze_manifest.parent,
                copied_publicized,
            )

            environment = dict(os.environ)
            environment.update({
                "DOTNET_CLI_HOME": str(temporary_root / "dotnet-home"),
                "NUGET_PACKAGES": str(temporary_root / "nuget-packages"),
                "DOTNET_NOLOGO": "1",
                "DOTNET_ROLL_FORWARD": environment.get(
                    "DOTNET_ROLL_FORWARD", "Major"),
            })
            dotnet_version = runner(
                [dotnet_command, "--version"], source, environment
            ).decode("utf-8", errors="replace").strip()
            if not dotnet_version:
                raise CandidateBuildError("dotnet version is unavailable")

            for configuration in BUILD_CONFIGURATIONS:
                runner(
                    [
                        dotnet_command,
                        "build",
                        "ONI_Together/ONI_Together.csproj",
                        "--configuration",
                        configuration,
                        "--nologo",
                        "--property:DoNotBuildAsMod=true",
                        "--property:RestoreLockedMode=true",
                        (
                            "--property:GameLibsFolder="
                            + str(copied_game_libs)
                        ),
                    ],
                    source,
                    environment,
                )

            runner(
                [
                    dotnet_command,
                    "build",
                    RELEASE_AUDIT_PROJECT,
                    "--configuration",
                    "Release",
                    "--nologo",
                    "--property:DoNotBuildAsMod=true",
                    "--property:RestoreLockedMode=true",
                    "--property:GameLibsFolder=" + str(copied_game_libs),
                ],
                source,
                environment,
            )

            # The copied inputs, not their original paths, are the build inputs.
            _verify_bound_directory(
                release_inputs["dependencySet"]["files"], copied_game_libs)
            _verify_bound_directory(
                release_inputs["publicizedDlls"], copied_publicized)
            _verify_extracted_candidate_files(
                source,
                manifest["candidateFiles"],
                str(manifest["objectFormat"]),
            )

            staging = Path(tempfile.mkdtemp(
                prefix=f".{output_dir.name}.", dir=parent))
            artifacts = _collect_build_artifacts(source, staging)
            release_audit_entrypoint = (
                source / "ONI_Together.HeadlessTests" / "bin" / "Release"
                / "net8.0" / RELEASE_AUDIT_ENTRYPOINT
            )
            release_audit_output = runner(
                [
                    dotnet_command,
                    str(release_audit_entrypoint),
                    "release-audit",
                    "--assembly",
                    str(
                        staging
                        / artifacts["Release"]["dll"]["path"]
                    ),
                    "--marker-file",
                    str(source / "scripts" / "release_forbidden_markers.txt"),
                    "--managed-dir",
                    str(copied_game_libs),
                    "--dependency-set-digest",
                    str(release_inputs["dependencySet"]["digest"]),
                ],
                source,
                environment,
            )
            release_audit_result = _validate_release_audit_result(
                release_audit_output)
            release_audit = _collect_release_audit(
                staging,
                release_audit_result,
                str(artifacts["Release"]["dll"]["sha256"]),
                verified_tree,
            )
            # Audit execution is still code execution. Re-prove that neither it
            # nor a lingering build child changed a tree-bound packaging input.
            _verify_extracted_candidate_files(
                source,
                manifest["candidateFiles"],
                str(manifest["objectFormat"]),
            )
            workshop_inputs, preview, validation_inputs = (
                _collect_workshop_inputs(frozen_workshop_inputs, staging)
            )
            source_evidence = _collect_source_evidence(
                private_freeze_manifest,
                archive_path,
                staging,
            )
            _snapshot_staged_release_inputs(
                release_inputs,
                private_freeze_manifest.parent,
                staging,
            )
            freeze_manifest_sha256 = _sha256_file(private_freeze_manifest)
            build_manifest: dict[str, object] = {
                "schemaVersion": BUILD_MANIFEST_SCHEMA_VERSION,
                "kind": BUILD_MANIFEST_KIND,
                "source": {
                    "treeHash": verified_tree,
                    "freezeManifestSha256": freeze_manifest_sha256,
                    "archiveSha256": manifest["archive"]["sha256"],
                },
                "sourceEvidence": source_evidence,
                "releaseInputs": release_inputs,
                "build": {
                    "dotnetVersion": dotnet_version,
                    "doNotBuildAsMod": True,
                    "restoreLockedMode": True,
                    "configurations": list(BUILD_CONFIGURATIONS),
                    "byteReproducibilityClaimed": False,
                },
                "artifacts": artifacts,
                "releaseAudit": release_audit,
                "workshopInputs": workshop_inputs,
                "preview": preview,
                "validationInputs": validation_inputs,
            }
            build_manifest_path = staging / BUILD_MANIFEST_NAME
            build_manifest_path.write_bytes(_canonical_json(build_manifest))
            build_manifest_sha256 = _sha256_file(build_manifest_path)
            (staging / BUILD_MANIFEST_DIGEST_NAME).write_text(
                build_manifest_sha256.removeprefix("sha256:")
                + f"  {BUILD_MANIFEST_NAME}\n",
                encoding="ascii",
            )
            verify_candidate_build_manifest(build_manifest_path)
            freeze._publish_directory_no_replace(staging, output_dir)
            staging = None

        return {
            "treeHash": verified_tree,
            "freezeManifestSha256": freeze_manifest_sha256,
            "manifest": str(output_dir / BUILD_MANIFEST_NAME),
            "manifestSha256": build_manifest_sha256,
            "debugDllSha256": artifacts["Debug"]["dll"]["sha256"],
            "releaseDllSha256": artifacts["Release"]["dll"]["sha256"],
        }
    except (
        CandidateBuildError,
        freeze.CandidateFreezeError,
        OSError,
        subprocess.SubprocessError,
        tarfile.TarError,
        ValueError,
        KeyError,
        TypeError,
    ) as error:
        if isinstance(error, CandidateBuildError):
            raise
        raise CandidateBuildError(str(error)) from error
    finally:
        if staging is not None:
            shutil.rmtree(staging, ignore_errors=True)


def verify_candidate_build_manifest(
    manifest_path: Path,
    *,
    expected_tree_hash: str | None = None,
    expected_release_dll_sha256: str | None = None,
) -> dict[str, object]:
    """Fail closed on a build manifest, all files, and optional expectations."""
    manifest_path = manifest_path.expanduser().absolute()
    try:
        manifest_payload = manifest_path.read_bytes()
    except OSError as error:
        raise CandidateBuildError(
            f"candidate build manifest is unreadable: {manifest_path}"
        ) from error
    _verify_digest_sidecar(
        manifest_path,
        BUILD_MANIFEST_DIGEST_NAME,
        BUILD_MANIFEST_NAME,
        manifest_payload,
    )
    try:
        manifest = json.loads(manifest_payload.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as error:
        raise CandidateBuildError(
            f"candidate build manifest is unreadable: {manifest_path}"
        ) from error
    if not isinstance(manifest, dict):
        raise CandidateBuildError(
            "candidate build manifest must be a JSON object")
    if (
        set(manifest) != {
            "schemaVersion",
            "kind",
            "source",
            "sourceEvidence",
            "releaseInputs",
            "build",
            "artifacts",
            "releaseAudit",
            "workshopInputs",
            "preview",
            "validationInputs",
        }
        or manifest.get("schemaVersion") != BUILD_MANIFEST_SCHEMA_VERSION
        or manifest.get("kind") != BUILD_MANIFEST_KIND
    ):
        raise CandidateBuildError(
            "candidate build manifest schema/kind is unsupported")

    source = manifest.get("source")
    if not isinstance(source, dict) or set(source) != {
        "treeHash", "freezeManifestSha256", "archiveSha256"
    }:
        raise CandidateBuildError("candidate build source binding is missing")
    tree_hash = source.get("treeHash")
    if not isinstance(tree_hash, str) or not tree_hash:
        raise CandidateBuildError("candidate build tree binding is missing")
    for field in ("freezeManifestSha256", "archiveSha256"):
        _require_sha256(source.get(field), f"source.{field}")
    if expected_tree_hash is not None and tree_hash != expected_tree_hash:
        raise CandidateBuildError(
            f"candidate source tree mismatch: {tree_hash} != "
            f"{expected_tree_hash}")
    release_inputs = _validate_release_inputs(
        manifest.get("releaseInputs"))
    _verify_staged_release_inputs(manifest_path.parent, release_inputs)
    _verify_source_evidence(
        manifest_path.parent,
        manifest.get("sourceEvidence"),
        source,
        release_inputs,
    )

    build = manifest.get("build")
    if (
        not isinstance(build, dict)
        or set(build) != {
            "dotnetVersion",
            "doNotBuildAsMod",
            "restoreLockedMode",
            "configurations",
            "byteReproducibilityClaimed",
        }
        or not isinstance(build.get("dotnetVersion"), str)
        or not build["dotnetVersion"].strip()
        or (
        build.get("doNotBuildAsMod") is not True
        or build.get("restoreLockedMode") is not True
        or build.get("byteReproducibilityClaimed") is not False
        or build.get("configurations") != list(BUILD_CONFIGURATIONS)
        )
    ):
        raise CandidateBuildError("candidate build policy binding is invalid")

    artifacts = manifest.get("artifacts")
    if not isinstance(artifacts, dict) or set(artifacts) != set(
        BUILD_CONFIGURATIONS
    ):
        raise CandidateBuildError(
            "candidate Debug/Release artifact set is incomplete")
    for configuration in BUILD_CONFIGURATIONS:
        record = artifacts[configuration]
        if not isinstance(record, dict) or set(record) != {
            "dll", "metadata"
        }:
            raise CandidateBuildError(
                f"candidate {configuration} artifacts are invalid")
        _verify_file_record(
            manifest_path.parent, record.get("dll"),
            f"artifacts.{configuration}.dll",
        )
        expected_base = Path("artifacts") / configuration
        if record["dll"].get("path") != (
            expected_base / "ONI_Together.dll"
        ).as_posix():
            raise CandidateBuildError(
                f"candidate {configuration} DLL path is invalid")
        metadata = record.get("metadata")
        if not isinstance(metadata, dict) or set(metadata) != {
            "modYaml", "modInfoYaml"
        }:
            raise CandidateBuildError(
                f"candidate {configuration} metadata is incomplete")
        _verify_file_record(
            manifest_path.parent,
            metadata["modYaml"],
            f"artifacts.{configuration}.metadata.modYaml",
        )
        if metadata["modYaml"].get("path") != (
            expected_base / "mod.yaml"
        ).as_posix():
            raise CandidateBuildError(
                f"candidate {configuration} mod.yaml path is invalid")
        _verify_file_record(
            manifest_path.parent,
            metadata["modInfoYaml"],
            f"artifacts.{configuration}.metadata.modInfoYaml",
        )
        if metadata["modInfoYaml"].get("path") != (
            expected_base / "mod_info.yaml"
        ).as_posix():
            raise CandidateBuildError(
                f"candidate {configuration} mod_info.yaml path is invalid")

    release_digest = artifacts["Release"]["dll"]["sha256"]
    if (
        expected_release_dll_sha256 is not None
        and release_digest != expected_release_dll_sha256
    ):
        raise CandidateBuildError(
            f"candidate Release DLL mismatch: {release_digest} != "
            f"{expected_release_dll_sha256}")

    release_audit_result = _verify_release_audit(
        manifest_path.parent,
        manifest.get("releaseAudit"),
        release_digest,
        tree_hash,
        release_inputs["dependencySet"]["digest"],
    )

    workshop_inputs = manifest.get("workshopInputs")
    expected_by_destination = {
        destination: relative
        for _, relative, destination in WORKSHOP_STAGE_INPUTS
    }
    expected_destinations = set(expected_by_destination)
    if not isinstance(workshop_inputs, list):
        raise CandidateBuildError("candidate Workshop inputs are missing")
    destinations: set[str] = set()
    for index, record in enumerate(workshop_inputs):
        if not isinstance(record, dict):
            raise CandidateBuildError(
                f"workshopInputs[{index}] is invalid")
        destination = record.get("destination")
        if not isinstance(destination, str) or destination in destinations:
            raise CandidateBuildError(
                "candidate Workshop destination is invalid/duplicate")
        destinations.add(destination)
        if record.get("path") != expected_by_destination.get(destination):
            raise CandidateBuildError(
                "candidate Workshop stage input path is invalid")
        _verify_file_record(
            manifest_path.parent,
            record,
            f"workshopInputs[{index}]",
            extra_keys=frozenset({"destination"}),
        )
    if destinations != expected_destinations:
        raise CandidateBuildError(
            "candidate Workshop stage input set is incomplete")

    preview = manifest.get("preview")
    if not isinstance(preview, dict):
        raise CandidateBuildError("candidate Workshop preview is missing")
    if preview.get("path") != PREVIEW_INPUT[1]:
        raise CandidateBuildError("candidate Workshop preview path is invalid")
    _verify_file_record(manifest_path.parent, preview, "preview")
    validation = manifest.get("validationInputs")
    if not isinstance(validation, dict) or set(validation) != {
        role for _, _, role in WORKSHOP_VALIDATION_INPUTS
    }:
        raise CandidateBuildError(
            "candidate release validation input set is incomplete")
    for role, record in validation.items():
        expected_path = {
            expected_role: relative
            for _, relative, expected_role in WORKSHOP_VALIDATION_INPUTS
        }[role]
        if not isinstance(record, dict) or record.get("path") != expected_path:
            raise CandidateBuildError(
                f"candidate validation input path is invalid: {role}")
        _verify_file_record(
            manifest_path.parent, record, f"validationInputs.{role}")
    marker_record = validation["forbiddenMarkerSet"]
    if (
        not isinstance(marker_record, dict)
        or release_audit_result["forbiddenMarkerSetSha256"]
            != marker_record.get("sha256")
    ):
        raise CandidateBuildError(
            "Release audit and Workshop marker-set bindings differ")
    _verify_unique_manifest_record_paths(manifest)
    return manifest


def _load_verified_freeze_manifest(path: Path) -> dict[str, object]:
    try:
        value = freeze._read_verified_manifest(path)
    except freeze.CandidateFreezeError as error:
        raise CandidateBuildError(str(error)) from error
    return value


def _snapshot_freeze_inputs(
    manifest_path: Path,
    destination: Path,
) -> tuple[Path, Path, dict[str, object]]:
    """Copy the signed manifest/archive once, then use only private bytes."""
    if manifest_path.name != freeze.MANIFEST_NAME:
        raise CandidateBuildError(
            f"freeze manifest must be named {freeze.MANIFEST_NAME}")
    destination.mkdir(parents=True, exist_ok=False)
    private_manifest = destination / freeze.MANIFEST_NAME
    private_sidecar = destination / freeze.MANIFEST_DIGEST_NAME
    try:
        shutil.copyfile(manifest_path, private_manifest)
        shutil.copyfile(
            manifest_path.parent / freeze.MANIFEST_DIGEST_NAME,
            private_sidecar,
        )
    except OSError as error:
        raise CandidateBuildError(
            "freeze manifest snapshot is unavailable") from error

    manifest = _load_verified_freeze_manifest(private_manifest)
    release_inputs = _validate_release_inputs(manifest.get("releaseInputs"))
    _snapshot_staged_release_inputs(
        release_inputs,
        manifest_path.parent,
        destination,
    )
    archive = manifest.get("archive")
    raw_archive_path = (
        archive.get("path") if isinstance(archive, dict) else None
    )
    if not isinstance(raw_archive_path, str):
        raise CandidateBuildError(
            "freeze manifest archive binding is missing")
    relative_archive = Path(raw_archive_path)
    if (
        relative_archive != Path(freeze.ARCHIVE_NAME)
        or relative_archive.is_absolute()
        or ".." in relative_archive.parts
    ):
        raise CandidateBuildError(
            "freeze manifest archive path is not the strict candidate archive")
    source_archive = manifest_path.parent / relative_archive
    private_archive = destination / relative_archive
    try:
        shutil.copyfile(source_archive, private_archive)
    except OSError as error:
        raise CandidateBuildError(
            "freeze archive snapshot is unavailable") from error
    return private_manifest, private_archive, manifest


def _snapshot_staged_release_inputs(
    release_inputs: Mapping[str, object],
    source_root: Path,
    destination_root: Path,
) -> None:
    dependency_set = release_inputs.get("dependencySet")
    dependency_files = dependency_set.get("files") \
        if isinstance(dependency_set, dict) else None
    for records in (
        dependency_files,
        release_inputs.get("publicizedDlls"),
    ):
        if not isinstance(records, list):
            raise CandidateBuildError(
                "frozen staged release input set is invalid")
        for record in records:
            _copy_staged_record(
                record, source_root, destination_root)


def _copy_staged_record(
    value: object, source_root: Path, destination_root: Path
) -> None:
    if not isinstance(value, dict):
        raise CandidateBuildError("frozen staged release input is invalid")
    staged_path = value.get("stagedPath")
    if not isinstance(staged_path, str):
        raise CandidateBuildError(
            "frozen staged release input path is invalid")
    source = source_root.joinpath(*PurePosixPath(staged_path).parts)
    destination = destination_root.joinpath(*PurePosixPath(staged_path).parts)
    _assert_file_identity(source, value, f"frozen input {staged_path}")
    destination.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, destination)
    _assert_file_identity(destination, value, f"snapshotted input {staged_path}")


def _verify_staged_release_inputs(
    root: Path, release_inputs: Mapping[str, object]
) -> None:
    dependency_set = release_inputs.get("dependencySet")
    dependency_files = dependency_set.get("files") \
        if isinstance(dependency_set, dict) else None
    expected: set[str] = set()
    for records in (
        dependency_files,
        release_inputs.get("publicizedDlls"),
    ):
        if not isinstance(records, list):
            raise CandidateBuildError(
                "candidate staged release input set is invalid")
        for record in records:
            if not isinstance(record, dict):
                raise CandidateBuildError(
                    "candidate staged release input is invalid")
            staged_path = record.get("stagedPath")
            if not isinstance(staged_path, str) or staged_path in expected:
                raise CandidateBuildError(
                    "candidate staged release path is invalid/duplicate")
            expected.add(staged_path)
            _assert_file_identity(
                root.joinpath(*PurePosixPath(staged_path).parts),
                record,
                f"candidate staged input {staged_path}",
            )
    release_root = root / freeze.RELEASE_INPUTS_DIRECTORY
    actual = {
        path.relative_to(root).as_posix()
        for path in release_root.rglob("*")
        if path.is_file()
    }
    if actual != expected:
        raise CandidateBuildError(
            "candidate staged release layout is incomplete or unexpected")


def _collect_source_evidence(
    private_manifest: Path,
    private_archive: Path,
    staging: Path,
) -> dict[str, dict[str, object]]:
    sources = {
        "manifest": private_manifest,
        "manifestDigest": (
            private_manifest.parent / freeze.MANIFEST_DIGEST_NAME
        ),
        "archive": private_archive,
    }
    result: dict[str, dict[str, object]] = {}
    for role, relative in SOURCE_EVIDENCE_PATHS.items():
        source = sources[role]
        destination = staging / relative
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, destination)
        result[role] = _file_record(destination, relative)
    return result


def _verify_source_evidence(
    root: Path,
    value: object,
    source_binding: Mapping[str, object],
    release_inputs: Mapping[str, object],
) -> None:
    if not isinstance(value, dict) or set(value) != set(
        SOURCE_EVIDENCE_PATHS
    ):
        raise CandidateBuildError(
            "candidate source evidence set is incomplete")
    with tempfile.TemporaryDirectory(
        prefix="candidate-source-evidence-"
    ) as temporary:
        snapshot = Path(temporary)
        for role, relative in SOURCE_EVIDENCE_PATHS.items():
            record = value[role]
            if not isinstance(record, dict) or record.get("path") != relative:
                raise CandidateBuildError(
                    f"candidate source evidence path is invalid: {role}")
            destination = snapshot / Path(relative).name
            _copy_verified_candidate_record(
                root,
                record,
                f"sourceEvidence.{role}",
                destination,
            )

        manifest_path = snapshot / freeze.MANIFEST_NAME
        archive_path = snapshot / freeze.ARCHIVE_NAME
        sidecar_path = snapshot / freeze.MANIFEST_DIGEST_NAME
        if not sidecar_path.is_file():
            raise CandidateBuildError(
                "candidate source evidence digest is unavailable")
        try:
            verified_tree = freeze.verify_candidate_archive(
                manifest_path, archive_path)
            evidence_manifest = json.loads(
                manifest_path.read_text(encoding="utf-8"))
        except (
            freeze.CandidateFreezeError,
            OSError,
            UnicodeDecodeError,
            json.JSONDecodeError,
        ) as error:
            raise CandidateBuildError(
                f"candidate source evidence is invalid: {error}") from error
        if verified_tree != source_binding.get("treeHash"):
            raise CandidateBuildError(
                "candidate source evidence tree binding is invalid")
        if _sha256_file(manifest_path) != source_binding.get(
            "freezeManifestSha256"
        ):
            raise CandidateBuildError(
                "candidate source evidence manifest digest is invalid")
        if _sha256_file(archive_path) != source_binding.get(
            "archiveSha256"
        ):
            raise CandidateBuildError(
                "candidate source evidence archive digest is invalid")
        if not isinstance(evidence_manifest, dict) or (
            _validate_release_inputs(
                evidence_manifest.get("releaseInputs")
            ) != release_inputs
        ):
            raise CandidateBuildError(
                "candidate source evidence release inputs are inconsistent")


def _validate_release_inputs(value: object) -> dict[str, object]:
    try:
        freeze._validate_release_inputs_schema(value)
    except freeze.CandidateFreezeError as error:
        raise CandidateBuildError(str(error)) from error
    if not isinstance(value, dict):
        raise CandidateBuildError("strict release inputs are missing")
    return json.loads(json.dumps(value, sort_keys=True))


def _copy_staged_release_inputs(
    value: object,
    source_root: Path,
    destination_dir: Path,
) -> None:
    records = value.get("files") if isinstance(value, dict) else value
    if not isinstance(records, list):
        raise CandidateBuildError("bound release input records are invalid")
    destination_dir.mkdir(parents=True, exist_ok=False)
    for record in records:
        if not isinstance(record, dict):
            raise CandidateBuildError("bound release input record is invalid")
        path = record.get("path")
        staged_path = record.get("stagedPath")
        if not isinstance(path, str) or not isinstance(staged_path, str):
            raise CandidateBuildError("bound release input path is invalid")
        source = source_root.joinpath(*PurePosixPath(staged_path).parts)
        destination = destination_dir.joinpath(*PurePosixPath(path).parts)
        destination.parent.mkdir(parents=True, exist_ok=True)
        _assert_file_identity(source, record, f"staged input {path}")
        shutil.copyfile(source, destination)
        _assert_file_identity(destination, record, f"copied input {path}")


def _verify_bound_directory(records: object, directory: Path) -> None:
    if not isinstance(records, list):
        raise CandidateBuildError("bound external input records are invalid")
    for record in records:
        if not isinstance(record, dict):
            raise CandidateBuildError("bound external input record is invalid")
        path = record.get("path")
        if not isinstance(path, str):
            raise CandidateBuildError("bound release path is invalid")
        _assert_file_identity(
            directory.joinpath(*PurePosixPath(path).parts),
            record,
            f"build input {path}",
        )


def _extract_verified_archive(
    archive_path: Path,
    destination: Path,
    raw_files: object,
) -> None:
    if not isinstance(raw_files, list):
        raise CandidateBuildError("freeze candidate file list is invalid")
    expected: dict[str, Mapping[str, object]] = {}
    for item in raw_files:
        if not isinstance(item, dict) or not isinstance(
            item.get("path"), str
        ):
            raise CandidateBuildError("freeze candidate file list is invalid")
        raw_path = item["path"]
        _validate_archive_member_path(raw_path)
        if raw_path in expected:
            raise CandidateBuildError(
                "freeze candidate file list contains a duplicate path")
        expected[raw_path] = item
    destination = destination.absolute()
    seen: set[str] = set()
    with tarfile.open(archive_path, mode="r:") as archive:
        for member in archive.getmembers():
            _validate_archive_member_path(member.name)
            if member.name in seen:
                raise CandidateBuildError(
                    f"archive contains duplicate path: {member.name}")
            record = expected.get(member.name)
            if record is None:
                raise CandidateBuildError(
                    f"archive contains unexpected path: {member.name}")
            seen.add(member.name)
            relative = PurePosixPath(member.name)
            target = destination.joinpath(*relative.parts)
            if any(
                parent.is_symlink()
                for parent in target.parents
                if parent != destination and destination in parent.parents
            ):
                raise CandidateBuildError(
                    f"archive path traverses a symlink: {member.name}")
            target.parent.mkdir(parents=True, exist_ok=True)
            if record.get("mode") == "120000":
                if not member.issym():
                    raise CandidateBuildError(
                        f"archive symlink mode mismatch: {member.name}")
                link_target = PurePosixPath(member.linkname)
                if (
                    not member.linkname
                    or link_target.is_absolute()
                    or any(
                        part in {"", ".", ".."}
                        for part in member.linkname.split("/")
                    )
                ):
                    raise CandidateBuildError(
                        f"unsafe candidate symlink: {member.name}")
                target.symlink_to(member.linkname)
            else:
                if record.get("mode") not in {"100644", "100755"}:
                    raise CandidateBuildError(
                        f"archive file mode is unsupported: {member.name}")
                if not member.isfile():
                    raise CandidateBuildError(
                        f"archive file mode mismatch: {member.name}")
                source = archive.extractfile(member)
                if source is None:
                    raise CandidateBuildError(
                        f"archive file is unreadable: {member.name}")
                with target.open("xb") as output:
                    shutil.copyfileobj(source, output)
                target.chmod(
                    0o755 if record.get("mode") == "100755" else 0o644)
    missing = sorted(set(expected) - seen)
    if missing:
        raise CandidateBuildError(
            "archive is missing candidate paths: " + ", ".join(missing))


def _validate_archive_member_path(raw_path: str) -> None:
    if (
        not raw_path
        or raw_path.startswith("/")
        or any(
            part in {"", ".", ".."}
            for part in raw_path.split("/")
        )
        or PurePosixPath(raw_path).is_absolute()
    ):
        raise CandidateBuildError(
            f"archive path escapes workspace: {raw_path}")


def _verify_extracted_candidate_files(
    source: Path, raw_files: object, object_format: str
) -> None:
    if object_format not in {"sha1", "sha256"}:
        raise CandidateBuildError("freeze object format is invalid")
    if not isinstance(raw_files, list):
        raise CandidateBuildError("freeze candidate file list is invalid")
    for record in raw_files:
        if not isinstance(record, dict):
            raise CandidateBuildError("freeze candidate file entry is invalid")
        raw_path = record.get("path")
        mode = record.get("mode")
        object_id = record.get("objectId")
        if (
            not isinstance(raw_path, str)
            or not isinstance(mode, str)
            or not isinstance(object_id, str)
        ):
            raise CandidateBuildError(
                "freeze candidate file identity is invalid")
        path = source / raw_path
        if mode == "120000":
            if not path.is_symlink():
                raise CandidateBuildError(
                    f"build changed candidate symlink: {raw_path}")
            payload = os.fsencode(os.readlink(path))
        else:
            if not path.is_file() or path.is_symlink():
                raise CandidateBuildError(
                    f"build changed candidate file type: {raw_path}")
            payload = path.read_bytes()
        actual = freeze._git_object_id(
            object_format, "blob", payload)
        if actual != object_id or len(payload) != record.get("size"):
            raise CandidateBuildError(
                f"build changed frozen candidate source: {raw_path}")


def _snapshot_tree_bound_workshop_inputs(
    source: Path,
    destination: Path,
    raw_files: object,
    object_format: str,
) -> Path:
    """Snapshot every static package input before executing candidate code."""
    if object_format not in {"sha1", "sha256"}:
        raise CandidateBuildError("freeze object format is invalid")
    if not isinstance(raw_files, list):
        raise CandidateBuildError("freeze candidate file list is invalid")
    records: dict[str, Mapping[str, object]] = {}
    for value in raw_files:
        if not isinstance(value, dict):
            raise CandidateBuildError(
                "freeze candidate file entry is invalid")
        raw_path = value.get("path")
        if not isinstance(raw_path, str) or raw_path in records:
            raise CandidateBuildError(
                "freeze candidate file identity is invalid")
        records[raw_path] = value

    required_paths = {
        source_name for source_name, _, _ in WORKSHOP_STAGE_INPUTS
    } | {
        source_name for source_name, _, _ in WORKSHOP_VALIDATION_INPUTS
    } | {PREVIEW_INPUT[0]}
    destination.mkdir(parents=True, exist_ok=False)
    for source_name in sorted(required_paths):
        record = records.get(source_name)
        if (
            record is None
            or record.get("type") != "blob"
            or record.get("mode") not in {"100644", "100755"}
            or not isinstance(record.get("objectId"), str)
            or not isinstance(record.get("size"), int)
        ):
            raise CandidateBuildError(
                "Workshop input is not a regular tree-bound blob: "
                + source_name)
        source_file = source / source_name
        if not source_file.is_file() or source_file.is_symlink():
            raise CandidateBuildError(
                "Workshop input is not a regular extracted file: "
                + source_name)
        payload = source_file.read_bytes()
        if (
            len(payload) != record["size"]
            or freeze._git_object_id(
                object_format, "blob", payload
            ) != record["objectId"]
        ):
            raise CandidateBuildError(
                "Workshop input does not match its frozen tree blob: "
                + source_name)
        snapshot = destination / source_name
        snapshot.parent.mkdir(parents=True, exist_ok=True)
        snapshot.write_bytes(payload)
    return destination


def _collect_build_artifacts(
    source: Path, staging: Path
) -> dict[str, object]:
    result: dict[str, object] = {}
    for configuration in BUILD_CONFIGURATIONS:
        source_dir = (
            source / "ONI_Together" / "bin" / configuration
            / "netstandard2.1"
        )
        destination_dir = staging / "artifacts" / configuration
        destination_dir.mkdir(parents=True)
        records: dict[str, dict[str, object]] = {}
        for filename in BUILD_OUTPUT_FILES:
            source_file = source_dir / filename
            if not source_file.is_file():
                raise CandidateBuildError(
                    f"{configuration} build output is missing: {source_file}")
            relative = (
                Path("artifacts") / configuration / filename
            ).as_posix()
            destination = staging / relative
            shutil.copyfile(source_file, destination)
            records[filename] = _file_record(destination, relative)
        result[configuration] = {
            "dll": records["ONI_Together.dll"],
            "metadata": {
                "modYaml": records["mod.yaml"],
                "modInfoYaml": records["mod_info.yaml"],
            },
        }
    return result


def _collect_release_audit(
    staging: Path,
    audit_result: Mapping[str, object],
    release_dll_sha256: str,
    source_tree_hash: str,
) -> dict[str, object]:
    result_path = staging / RELEASE_AUDIT_RESULT_PATH
    result_path.parent.mkdir(parents=True, exist_ok=True)
    result_path.write_bytes(_canonical_json(audit_result))
    return {
        "schemaVersion": 1,
        "kind": RELEASE_AUDIT_KIND,
        "sourceTreeHash": source_tree_hash,
        "targetReleaseDllSha256": release_dll_sha256,
        "dependencySetDigest": audit_result["dependencySetDigest"],
        "tool": {
            "project": RELEASE_AUDIT_PROJECT,
            "entrypoint": RELEASE_AUDIT_ENTRYPOINT,
        },
        "result": _file_record(result_path, RELEASE_AUDIT_RESULT_PATH),
    }


def _verify_release_audit(
    root: Path,
    value: object,
    release_dll_sha256: object,
    source_tree_hash: object,
    dependency_set_digest: object,
) -> dict[str, object]:
    if not isinstance(value, dict) or set(value) != {
        "schemaVersion",
        "kind",
        "sourceTreeHash",
        "targetReleaseDllSha256",
        "dependencySetDigest",
        "tool",
        "result",
    }:
        raise CandidateBuildError(
            "candidate frozen Release audit binding is invalid")
    if (
        value.get("schemaVersion") != 1
        or value.get("kind") != RELEASE_AUDIT_KIND
        or value.get("sourceTreeHash") != source_tree_hash
    ):
        raise CandidateBuildError(
            "candidate Release audit source-tree binding is invalid")
    if value.get("targetReleaseDllSha256") != release_dll_sha256:
        raise CandidateBuildError(
            "candidate Release audit targets the wrong Release DLL")
    if value.get("dependencySetDigest") != dependency_set_digest:
        raise CandidateBuildError(
            "candidate Release audit targets the wrong dependency set")

    tool = value.get("tool")
    if not isinstance(tool, dict) or tool != {
        "project": RELEASE_AUDIT_PROJECT,
        "entrypoint": RELEASE_AUDIT_ENTRYPOINT,
    }:
        raise CandidateBuildError(
            "candidate frozen Release audit tool identity is invalid")

    result = value.get("result")
    if not isinstance(result, dict) or result.get(
        "path"
    ) != RELEASE_AUDIT_RESULT_PATH:
        raise CandidateBuildError(
            "candidate frozen Release audit result is invalid")
    payload = _read_verified_file_record(
        root, result, "releaseAudit.result")
    audit_result = _validate_release_audit_result(payload)
    if audit_result["dependencySetDigest"] != dependency_set_digest:
        raise CandidateBuildError(
            "Release audit result targets the wrong dependency set")
    return audit_result


def _validate_release_audit_result(payload: bytes) -> dict[str, object]:
    try:
        value = json.loads(payload.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as error:
        raise CandidateBuildError(
            "Release assembly audit did not emit valid JSON") from error
    if not isinstance(value, dict) or set(value) != RELEASE_AUDIT_RESULT_KEYS:
        raise CandidateBuildError(
            "Release assembly audit result schema is invalid")
    if type(value["success"]) is not bool or value["success"] is not True:
        raise CandidateBuildError("Release assembly audit failed")
    if (
        value["schemaVersion"] != RELEASE_AUDIT_RESULT_SCHEMA_VERSION
        or value["kind"] != RELEASE_AUDIT_RESULT_KIND
        or value["protocolVersion"] != RELEASE_AUDIT_REQUIRED_PROTOCOL_VERSION
        or value["requiredProtocolVersion"]
            != RELEASE_AUDIT_REQUIRED_PROTOCOL_VERSION
    ):
        raise CandidateBuildError(
            "Release assembly audit is not bound to Protocol 13")
    if not isinstance(value["assemblyVersion"], str) or not value[
        "assemblyVersion"
    ]:
        raise CandidateBuildError(
            "Release assembly audit assembly version is invalid")
    _require_sha256(
        value["forbiddenMarkerSetSha256"],
        "releaseAudit.result.forbiddenMarkerSetSha256",
    )
    _require_sha256(
        value["dependencySetDigest"],
        "releaseAudit.result.dependencySetDigest",
    )
    _require_sha256(
        value["mergedDependencyClosureDigest"],
        "releaseAudit.result.mergedDependencyClosureDigest",
    )
    for field in (
        "requiredP13ManifestTypes",
        "p13ManifestTypes",
        "missingP13ManifestTypes",
        "legacyPacketTypes",
        "resources",
        "nonEmbeddedResources",
        "forbiddenReleaseTypes",
        "forbiddenStringArtifacts",
        "forbiddenReleaseSymbols",
        "dependencyAssemblies",
        "mergedDependencyAssemblies",
    ):
        if not isinstance(value[field], list):
            raise CandidateBuildError(
                f"Release assembly audit field is invalid: {field}")
        if any(
            not isinstance(entry, str) or not entry
            for entry in value[field]
        ):
            raise CandidateBuildError(
                f"Release assembly audit field has invalid entries: {field}")
        if value[field] != sorted(set(value[field])):
            raise CandidateBuildError(
                f"Release assembly audit field is not canonical: {field}")
    for field in (
        "missingP13ManifestTypes",
        "legacyPacketTypes",
        "nonEmbeddedResources",
        "forbiddenReleaseTypes",
        "forbiddenStringArtifacts",
        "forbiddenReleaseSymbols",
    ):
        if value[field] != []:
            raise CandidateBuildError(
                f"Release assembly audit policy failed: {field}")
    required_types = value["requiredP13ManifestTypes"]
    if not required_types or value["p13ManifestTypes"] != required_types:
        raise CandidateBuildError(
            "Release assembly audit P13 manifest inventory is invalid")
    if not value["dependencyAssemblies"] or not value[
        "mergedDependencyAssemblies"
    ]:
        raise CandidateBuildError(
            "Release assembly audit dependency closure is empty")
    return value


def _collect_workshop_inputs(
    source: Path, staging: Path
) -> tuple[
    list[dict[str, object]],
    dict[str, object],
    dict[str, dict[str, object]],
]:
    stage_records: list[dict[str, object]] = []
    for source_name, relative, destination_name in WORKSHOP_STAGE_INPUTS:
        source_file = source / source_name
        destination = staging / relative
        destination.parent.mkdir(parents=True, exist_ok=True)
        if not source_file.is_file():
            raise CandidateBuildError(
                f"Workshop source input is missing: {source_name}")
        shutil.copyfile(source_file, destination)
        stage_records.append({
            **_file_record(destination, relative),
            "destination": destination_name,
        })

    validation_records: dict[str, dict[str, object]] = {}
    for source_name, relative, role in WORKSHOP_VALIDATION_INPUTS:
        source_file = source / source_name
        destination = staging / relative
        destination.parent.mkdir(parents=True, exist_ok=True)
        if not source_file.is_file():
            raise CandidateBuildError(
                f"release validation input is missing: {source_name}")
        shutil.copyfile(source_file, destination)
        validation_records[role] = _file_record(destination, relative)

    preview_source, preview_relative = PREVIEW_INPUT
    preview_path = staging / preview_relative
    preview_path.parent.mkdir(parents=True, exist_ok=True)
    if not (source / preview_source).is_file():
        raise CandidateBuildError(
            f"Workshop preview input is missing: {preview_source}")
    shutil.copyfile(source / preview_source, preview_path)
    return (
        stage_records,
        _file_record(preview_path, preview_relative),
        validation_records,
    )


def _file_record(path: Path, relative: str) -> dict[str, object]:
    return {
        "path": relative,
        "sha256": _sha256_file(path),
        "size": path.stat().st_size,
    }


def _verify_file_record(
    root: Path,
    value: object,
    label: str,
    *,
    extra_keys: frozenset[str] = frozenset(),
) -> None:
    _require_file_record_keys(value, label, extra_keys)
    path = _validated_candidate_record_path(root, value, label)
    assert isinstance(value, dict)
    _assert_file_identity(path, value, label)


def _read_verified_file_record(
    root: Path, value: object, label: str
) -> bytes:
    """Read once, then verify and consume exactly the bytes that were read."""
    _require_file_record_keys(value, label)
    path = _validated_candidate_record_path(root, value, label)
    assert isinstance(value, dict)
    expected_size = value["size"]
    try:
        payload = path.read_bytes()
    except OSError as error:
        raise CandidateBuildError(f"{label} is unavailable: {path}") from error
    actual_sha256 = (
        "sha256:" + hashlib.sha256(payload).hexdigest()
    )
    if (
        len(payload) != expected_size
        or actual_sha256 != value.get("sha256")
    ):
        raise CandidateBuildError(f"{label} SHA-256/size mismatch: {path}")
    return payload


def _copy_verified_candidate_record(
    root: Path,
    value: object,
    label: str,
    destination: Path,
) -> None:
    _require_file_record_keys(value, label)
    path = _validated_candidate_record_path(root, value, label)
    assert isinstance(value, dict)
    digest = hashlib.sha256()
    size = 0
    destination.parent.mkdir(parents=True, exist_ok=True)
    try:
        with path.open("rb") as source, destination.open("xb") as output:
            while chunk := source.read(1024 * 1024):
                digest.update(chunk)
                size += len(chunk)
                output.write(chunk)
    except OSError as error:
        raise CandidateBuildError(
            f"{label} could not be snapshotted: {path}") from error
    actual = "sha256:" + digest.hexdigest()
    if size != value["size"] or actual != value["sha256"]:
        raise CandidateBuildError(
            f"{label} SHA-256/size mismatch: {path}")


def _require_file_record_keys(
    value: object,
    label: str,
    extra_keys: frozenset[str] = frozenset(),
) -> None:
    if not isinstance(value, dict) or set(value) != (
        {"path", "sha256", "size"} | set(extra_keys)
    ):
        raise CandidateBuildError(f"{label} file record is invalid")


def _validated_candidate_record_path(
    root: Path,
    value: object,
    label: str,
) -> Path:
    if not isinstance(value, dict):
        raise CandidateBuildError(f"{label} is missing")
    raw_path = value.get("path")
    if not isinstance(raw_path, str) or not raw_path:
        raise CandidateBuildError(f"{label}.path is invalid")
    relative = Path(raw_path)
    if (
        relative.is_absolute()
        or ".." in relative.parts
        or "." in relative.parts
    ):
        raise CandidateBuildError(f"{label}.path escapes candidate directory")
    size = value.get("size")
    if not isinstance(size, int) or size < 0:
        raise CandidateBuildError(f"{label}.size is invalid")
    _require_sha256(value.get("sha256"), f"{label}.sha256")

    root = root.absolute()
    candidate = root / relative
    current = root
    for part in relative.parts:
        current = current / part
        if current.is_symlink():
            raise CandidateBuildError(
                f"{label}.path traverses a symlink")
    if not candidate.is_file():
        raise CandidateBuildError(f"{label} is unavailable: {candidate}")
    try:
        resolved_root = root.resolve(strict=True)
        resolved_candidate = candidate.resolve(strict=True)
    except OSError as error:
        raise CandidateBuildError(
            f"{label} is unavailable: {candidate}") from error
    if (
        resolved_candidate == resolved_root
        or resolved_root not in resolved_candidate.parents
    ):
        raise CandidateBuildError(
            f"{label}.path escapes candidate directory")
    return candidate


def _verify_unique_manifest_record_paths(
    manifest: Mapping[str, object],
) -> None:
    records: list[tuple[str, object]] = []
    source_evidence = manifest["sourceEvidence"]
    assert isinstance(source_evidence, dict)
    records.extend(
        (f"sourceEvidence.{role}", record)
        for role, record in source_evidence.items()
    )
    artifacts = manifest["artifacts"]
    assert isinstance(artifacts, dict)
    for configuration, value in artifacts.items():
        assert isinstance(value, dict)
        records.append(
            (f"artifacts.{configuration}.dll", value["dll"]))
        metadata = value["metadata"]
        assert isinstance(metadata, dict)
        records.extend(
            (
                f"artifacts.{configuration}.metadata.{role}",
                record,
            )
            for role, record in metadata.items()
        )
    release_audit = manifest["releaseAudit"]
    assert isinstance(release_audit, dict)
    records.append(("releaseAudit.result", release_audit["result"]))
    workshop_inputs = manifest["workshopInputs"]
    assert isinstance(workshop_inputs, list)
    records.extend(
        (f"workshopInputs[{index}]", record)
        for index, record in enumerate(workshop_inputs)
    )
    records.append(("preview", manifest["preview"]))
    validation = manifest["validationInputs"]
    assert isinstance(validation, dict)
    records.extend(
        (f"validationInputs.{role}", record)
        for role, record in validation.items()
    )

    seen: dict[str, str] = {}
    for label, value in records:
        if not isinstance(value, dict) or not isinstance(
            value.get("path"), str
        ):
            raise CandidateBuildError(f"{label}.path is invalid")
        path = value["path"]
        previous = seen.get(path)
        if previous is not None:
            raise CandidateBuildError(
                f"candidate file record path is aliased: "
                f"{previous} and {label}")
        seen[path] = label


def _assert_file_identity(
    path: Path, record: Mapping[str, object], label: str
) -> None:
    if not path.is_file():
        raise CandidateBuildError(f"{label} is unavailable: {path}")
    digest = hashlib.sha256()
    actual_size = 0
    try:
        with path.open("rb") as source:
            while chunk := source.read(1024 * 1024):
                digest.update(chunk)
                actual_size += len(chunk)
    except OSError as error:
        raise CandidateBuildError(
            f"{label} is unavailable: {path}") from error
    actual_sha256 = "sha256:" + digest.hexdigest()
    if actual_size != record.get("size") or actual_sha256 != record.get(
        "sha256"
    ):
        raise CandidateBuildError(
            f"{label} SHA-256/size mismatch: {path}")


def _require_sha256(value: object, label: str) -> str:
    if not isinstance(value, str) or not value.startswith("sha256:"):
        raise CandidateBuildError(f"{label} is not a SHA-256 digest")
    digest = value.removeprefix("sha256:")
    if len(digest) != 64 or any(
        character not in "0123456789abcdef" for character in digest
    ):
        raise CandidateBuildError(f"{label} is not a SHA-256 digest")
    return value


def _verify_digest_sidecar(
    manifest_path: Path,
    sidecar_name: str,
    expected_name: str,
    manifest_payload: bytes,
) -> None:
    if manifest_path.name != expected_name:
        raise CandidateBuildError(
            f"candidate build manifest must be named {expected_name}")
    sidecar = manifest_path.parent / sidecar_name
    try:
        fields = sidecar.read_text(encoding="ascii").split()
    except OSError as error:
        raise CandidateBuildError(
            f"candidate build manifest digest is unavailable: {sidecar}"
        ) from error
    if len(fields) != 2 or fields[1] != expected_name:
        raise CandidateBuildError(
            "candidate build manifest digest sidecar is malformed")
    actual = hashlib.sha256(manifest_payload).hexdigest()
    if fields[0].lower() != actual:
        raise CandidateBuildError(
            "candidate build manifest SHA-256 mismatch")


def _sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as source:
        while chunk := source.read(1024 * 1024):
            digest.update(chunk)
    return "sha256:" + digest.hexdigest()


def _canonical_json(value: object) -> bytes:
    return (
        json.dumps(
            value,
            ensure_ascii=True,
            sort_keys=True,
            separators=(",", ":"),
        )
        + "\n"
    ).encode("utf-8")


def _run_command(
    command: Sequence[str],
    cwd: Path,
    environment: Mapping[str, str],
) -> bytes:
    try:
        completed = subprocess.run(
            list(command),
            cwd=cwd,
            env=dict(environment),
            check=True,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
        )
    except FileNotFoundError as error:
        raise CandidateBuildError(
            f"required command is unavailable: {command[0]}") from error
    except subprocess.CalledProcessError as error:
        stderr = error.stderr.decode("utf-8", errors="replace").strip()
        raise CandidateBuildError(
            f"command failed ({' '.join(command)}): {stderr}") from error
    return completed.stdout


def _parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description=(
            "Build Debug/Release only from a verified frozen ONI Together "
            "release candidate."
        ))
    subparsers = parser.add_subparsers(dest="command", required=True)
    build = subparsers.add_parser("build")
    build.add_argument("--freeze-manifest", type=Path, required=True)
    build.add_argument("--output-dir", type=Path, required=True)
    build.add_argument("--dotnet", default="dotnet")
    verify = subparsers.add_parser("verify")
    verify.add_argument("--manifest", type=Path, required=True)
    verify.add_argument("--expect-tree")
    verify.add_argument("--expect-release-dll-sha256")
    return parser


def main(argv: Sequence[str] | None = None) -> int:
    arguments = _parser().parse_args(argv)
    try:
        if arguments.command == "build":
            result = build_frozen_candidate(
                arguments.freeze_manifest,
                arguments.output_dir,
                dotnet_command=arguments.dotnet,
            )
        else:
            manifest = verify_candidate_build_manifest(
                arguments.manifest,
                expected_tree_hash=arguments.expect_tree,
                expected_release_dll_sha256=(
                    arguments.expect_release_dll_sha256
                ),
            )
            result = {
                "verified": True,
                "treeHash": manifest["source"]["treeHash"],
                "releaseDllSha256": (
                    manifest["artifacts"]["Release"]["dll"]["sha256"]
                ),
            }
    except CandidateBuildError as error:
        print(json.dumps(
            {"ok": False, "error": str(error)}, sort_keys=True))
        return 1
    print(json.dumps(
        {"ok": True, **result},
        ensure_ascii=True,
        sort_keys=True,
        indent=2,
    ))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
