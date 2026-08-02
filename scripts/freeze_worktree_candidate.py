#!/usr/bin/env python3
"""Freeze the current worktree into a reproducible, non-committing candidate.

The candidate's canonical identity is its Git tree hash.  A pair of isolated
temporary indexes and object databases prove that the same worktree snapshot
produces the same tree twice.  The real index, object database, worktree, and
refs are never write targets.
"""

from __future__ import annotations

import argparse
from contextlib import contextmanager
import ctypes
from dataclasses import dataclass
import errno
import hashlib
import io
import json
import os
from pathlib import Path, PurePosixPath
import platform
import re
import shutil
import stat
import subprocess
import tarfile
import tempfile
from typing import Iterator, Mapping, Sequence
import xml.etree.ElementTree as ElementTree
import zlib


ARCHIVE_NAME = "candidate.tar"
MANIFEST_NAME = "manifest.json"
MANIFEST_DIGEST_NAME = "manifest.json.sha256"
MANIFEST_SCHEMA_VERSION = 2
MANIFEST_KIND = "oni-together-frozen-worktree-candidate"
RELEASE_PROFILE = "oni-together-release-v2"
IDENTITY_POLICY_REASON = (
    "Git tree identity is independent of archive container metadata and "
    "Python/tar implementation versions."
)
PUBLICIZED_PROVENANCE_KIND = "locked-assembly-publicizer-byte-replay"
PUBLICIZER_PACKAGE_ID = "bepinex.assemblypublicizer.cli"
PUBLICIZER_COMMAND = "assembly-publicizer"
RELEASE_DEPENDENCY_SOURCES = (
    "ONI_Together.HeadlessTests/ManagedAssemblyMetadataReader.cs",
    "ONI_Together.HeadlessTests/ReleaseDependencyClosure.cs",
)
RELEASE_INPUTS_DIRECTORY = "release-inputs"
RESOLVER_STAGE_DIRECTORY = f"{RELEASE_INPUTS_DIRECTORY}/resolver"
PUBLICIZED_STAGE_DIRECTORY = f"{RELEASE_INPUTS_DIRECTORY}/publicized"
REQUIRED_PROJECT_LOCKS = (
    "ONI_Together/packages.lock.json",
    "ONI_Together_API/packages.lock.json",
    "ONI_Together_DedicatedServer/packages.lock.json",
    "ONI_Together.HeadlessTests/packages.lock.json",
    "Shared/packages.lock.json",
)
REQUIRED_GAME_DLLS = (
    "Assembly-CSharp.dll",
    "Assembly-CSharp-firstpass.dll",
    "0Harmony.dll",
    "FMODUnity.dll",
    "UnityEngine.dll",
    "UnityEngine.CoreModule.dll",
    "Newtonsoft.Json.dll",
    "Unity.TextMeshPro.dll",
    "UnityEngine.AssetBundleModule.dll",
    "UnityEngine.PhysicsModule.dll",
    "UnityEngine.Physics2DModule.dll",
    "UnityEngine.ParticleSystemModule.dll",
    "UnityEngine.ImageConversionModule.dll",
    "UnityEngine.IMGUIModule.dll",
    "UnityEngine.TextRenderingModule.dll",
    "UnityEngine.UI.dll",
    "UnityEngine.UIModule.dll",
    "UnityEngine.UnityWebRequestModule.dll",
    "UnityEngine.InputLegacyModule.dll",
    "com.rlabrecque.steamworks.net.dll",
    "ImGui.NET.dll",
    "System.Memory.dll",
    "System.Runtime.CompilerServices.Unsafe.dll",
    "ImGui.dll",
)
REQUIRED_PUBLICIZED_DLLS = (
    "Assembly-CSharp_public.dll",
    "Assembly-CSharp-firstpass_public.dll",
)
PUBLICIZED_SOURCE_DLLS = (
    "Assembly-CSharp.dll",
    "Assembly-CSharp-firstpass.dll",
)


class CandidateFreezeError(RuntimeError):
    """Raised when a candidate cannot be captured or verified exactly."""


@dataclass(frozen=True)
class _Capture:
    tree_hash: str
    environment: Mapping[str, str]


@dataclass(frozen=True)
class _TreeEntry:
    mode: str
    object_type: str
    object_id: str
    path: str


@dataclass(frozen=True)
class _ReleaseCaptureInputs:
    project_locks: Sequence[tuple[str, Path]]
    resolver_root: Path
    publicized_root: Path
    dotnet_command: str


def freeze_worktree_candidate(
    repo: Path,
    output_dir: Path,
    *,
    tool_locks: Sequence[tuple[str, Path]] = (),
    external_dlls: Sequence[tuple[str, Path]] = (),
    temp_root: Path | None = None,
    _release_inputs: _ReleaseCaptureInputs | None = None,
) -> dict[str, object]:
    """Capture, verify, and atomically publish one candidate directory."""
    repo_root = _repository_root(repo)
    output_dir = output_dir.expanduser().absolute()
    _require_path_outside_directory(
        output_dir,
        repo_root,
        "candidate output",
        "captured repository",
    )
    if temp_root is not None:
        temp_root = temp_root.expanduser().absolute()
        _require_path_outside_directory(
            temp_root,
            repo_root,
            "candidate temporary root",
            "captured repository",
        )
    if _path_lexists(output_dir):
        raise CandidateFreezeError(
            f"candidate output already exists: {output_dir}")
    if temp_root is not None:
        temp_root.mkdir(parents=True, exist_ok=True)

    base_head = _git_text(
        repo_root, ["rev-parse", "--verify", "HEAD^{commit}"])
    object_format = _git_text(
        repo_root, ["rev-parse", "--show-object-format"])
    if object_format not in {"sha1", "sha256"}:
        raise CandidateFreezeError(
            f"unsupported Git object format: {object_format}")
    real_objects = _absolute_git_path(repo_root, "objects")
    real_index = _absolute_git_path(repo_root, "index")
    initial_index_state = _path_state(real_index)

    parent = output_dir.parent
    parent.mkdir(parents=True, exist_ok=True)
    staging: Path | None = None
    try:
        with tempfile.TemporaryDirectory(
            prefix="candidate-capture-a-", dir=temp_root
        ) as first_temp, tempfile.TemporaryDirectory(
            prefix="candidate-capture-b-", dir=temp_root
        ) as second_temp:
            first = _capture_once(
                repo_root, Path(first_temp), base_head, real_objects)
            second = _capture_once(
                repo_root, Path(second_temp), base_head, real_objects)
            if first.tree_hash != second.tree_hash:
                raise CandidateFreezeError(
                    "worktree changed during freeze: independent tree hashes "
                    f"differ ({first.tree_hash} != {second.tree_hash})")

            tree_hash = first.tree_hash
            entries = _tree_entries(
                repo_root, first.environment, tree_hash)
            changes = _tree_changes(
                repo_root, first.environment, base_head, tree_hash)
            hashed_inputs = {
                "toolLocks": _hash_named_inputs(tool_locks),
                "externalDlls": _hash_named_inputs(external_dlls),
            }
            release_inputs: dict[str, object] | None = None
            if _release_inputs is not None:
                release_inputs = _capture_release_inputs(
                    repo_root,
                    entries,
                    _release_inputs,
                    temp_root,
                )

            staging = Path(tempfile.mkdtemp(
                prefix=f".{output_dir.name}.", dir=parent))
            archive_path = staging / ARCHIVE_NAME
            blob_sizes = _write_candidate_archive(
                repo_root, first.environment, entries, archive_path)
            archive_sha256 = _sha256_file(archive_path)
            status_by_path = {
                str(change["path"]): str(change["status"])
                for change in changes
                if change["status"] != "D"
            }
            candidate_files = [
                {
                    "path": entry.path,
                    "mode": entry.mode,
                    "type": entry.object_type,
                    "objectId": entry.object_id,
                    "size": blob_sizes[entry.object_id],
                    "status": status_by_path.get(entry.path, "="),
                }
                for entry in entries
            ]
            manifest: dict[str, object] = {
                "schemaVersion": MANIFEST_SCHEMA_VERSION,
                "kind": MANIFEST_KIND,
                "baseHead": base_head,
                "objectFormat": object_format,
                "treeHash": tree_hash,
                "treeHashFirst": first.tree_hash,
                "treeHashSecond": second.tree_hash,
                "canonicalIdentity": {
                    "kind": "git-tree",
                    "value": tree_hash,
                },
                "identityPolicy": {
                    "treeHashIsCanonical": True,
                    "archiveAndManifestSha256AreArtifactChecksums": True,
                    "reason": (
                        IDENTITY_POLICY_REASON
                    ),
                },
                "changes": changes,
                "candidateFiles": candidate_files,
                "inputs": hashed_inputs,
                "archive": {
                    "path": ARCHIVE_NAME,
                    "format": "tar",
                    "normalizedMtime": 0,
                    "sha256": archive_sha256,
                    "size": archive_path.stat().st_size,
                    "verifiedTreeHash": tree_hash,
                },
            }
            if release_inputs is not None:
                manifest["releaseInputs"] = release_inputs
                if _release_inputs is None:
                    raise CandidateFreezeError(
                        "release capture inputs disappeared")
                _stage_release_inputs(
                    release_inputs,
                    _release_inputs,
                    staging,
                )
            _validate_manifest_schema(manifest)
            _verify_archive_payload(manifest, archive_path)
            if release_inputs is not None:
                _verify_release_lock_payloads(
                    release_inputs, archive_path)

            manifest_path = staging / MANIFEST_NAME
            manifest_path.write_bytes(_canonical_json(manifest))
            manifest_sha256 = _sha256_file(manifest_path)
            (staging / MANIFEST_DIGEST_NAME).write_text(
                f"{manifest_sha256.removeprefix('sha256:')}  "
                f"{MANIFEST_NAME}\n",
                encoding="ascii",
            )

            if _path_state(real_index) != initial_index_state:
                raise CandidateFreezeError(
                    "real Git index changed while candidate was freezing")
            if _git_text(
                repo_root, ["rev-parse", "--verify", "HEAD^{commit}"]
            ) != base_head:
                raise CandidateFreezeError(
                    "HEAD changed while candidate was freezing")

            _publish_directory_no_replace(staging, output_dir)
            staging = None

        return {
            "baseHead": base_head,
            "treeHash": tree_hash,
            "treeHashFirst": first.tree_hash,
            "treeHashSecond": second.tree_hash,
            "archive": str(output_dir / ARCHIVE_NAME),
            "archiveSha256": archive_sha256,
            "manifest": str(output_dir / MANIFEST_NAME),
            "manifestSha256": manifest_sha256,
            "canonicalIdentity": tree_hash,
        }
    except (CandidateFreezeError, OSError, subprocess.SubprocessError,
            tarfile.TarError, ValueError) as error:
        if isinstance(error, CandidateFreezeError):
            raise
        raise CandidateFreezeError(str(error)) from error
    finally:
        if staging is not None:
            shutil.rmtree(staging, ignore_errors=True)


def freeze_release_candidate(
    repo: Path,
    output_dir: Path,
    *,
    game_libs: Path,
    publicized_assemblies: Path,
    dotnet_command: str = "dotnet",
    temp_root: Path | None = None,
) -> dict[str, object]:
    """Freeze an ONI Together release with every fixed build input required."""
    repo_root = _repository_root(repo)
    game_libs = game_libs.expanduser().absolute()
    publicized_assemblies = publicized_assemblies.expanduser().absolute()
    derived_contract = _derive_release_input_contract(repo_root)
    frozen_contract = {
        "projectLocks": REQUIRED_PROJECT_LOCKS,
        "gameDlls": REQUIRED_GAME_DLLS,
        "publicizedDlls": REQUIRED_PUBLICIZED_DLLS,
        "publicizedSourceDlls": PUBLICIZED_SOURCE_DLLS,
        "publicizedMappingDeclared": True,
        "publicizedReplayDeclared": True,
    }
    if derived_contract != frozen_contract:
        raise CandidateFreezeError(
            "MSBuild release inputs drift from the frozen release contract")
    project_locks = tuple(
        (name, repo_root / name) for name in REQUIRED_PROJECT_LOCKS)
    return freeze_worktree_candidate(
        repo_root,
        output_dir,
        tool_locks=project_locks,
        temp_root=temp_root,
        _release_inputs=_ReleaseCaptureInputs(
            project_locks=project_locks,
            resolver_root=game_libs,
            publicized_root=publicized_assemblies,
            dotnet_command=dotnet_command,
        ),
    )


def _capture_release_inputs(
    repo_root: Path,
    entries: Sequence[_TreeEntry],
    inputs: _ReleaseCaptureInputs,
    temp_root: Path | None,
) -> dict[str, object]:
    resolver_root = inputs.resolver_root.resolve(strict=True)
    publicized_root = inputs.publicized_root.resolve(strict=True)
    _require_exact_dll_root(resolver_root)
    _require_exact_dll_root(publicized_root)
    for source in RELEASE_DEPENDENCY_SOURCES:
        _require_captured_file(repo_root, entries, source)
    _require_captured_file(repo_root, entries, ".config/dotnet-tools.json")

    with tempfile.TemporaryDirectory(
        prefix="release-dependency-capture-", dir=temp_root
    ) as temporary:
        scratch = Path(temporary)
        environment = dict(os.environ)
        environment.update({
            "DOTNET_CLI_HOME": str(scratch / "dotnet-home"),
            "NUGET_PACKAGES": str(scratch / "nuget-packages"),
            "DOTNET_NOLOGO": "1",
            "DOTNET_ROLL_FORWARD": "Major",
        })
        scanner = _run_dependency_scanner(
            repo_root,
            resolver_root,
            publicized_root,
            inputs.dotnet_command,
            scratch,
            environment,
        )
        dependency_set = scanner.get("dependencySet")
        publicized_files = scanner.get("publicizedFiles")
        if not isinstance(dependency_set, dict) or not isinstance(
            publicized_files, list
        ):
            raise CandidateFreezeError(
                "release dependency scanner output is invalid")
        dependency_records = dependency_set.get("files")
        if not isinstance(dependency_records, list):
            raise CandidateFreezeError(
                "release dependency scanner file set is invalid")
        _attach_staged_paths(
            dependency_records, RESOLVER_STAGE_DIRECTORY)
        _attach_staged_paths(
            publicized_files, PUBLICIZED_STAGE_DIRECTORY)

        provenance = _replay_publicized_assemblies(
            repo_root,
            resolver_root,
            publicized_root,
            inputs.dotnet_command,
            scratch,
            environment,
        )
        dotnet_version = _run_command(
            [inputs.dotnet_command, "--version"],
            environment=environment,
        ).decode("utf-8", errors="replace").strip()
        if not dotnet_version:
            raise CandidateFreezeError("dotnet version is unavailable")

    for source in RELEASE_DEPENDENCY_SOURCES:
        _require_captured_file(repo_root, entries, source)
    _require_captured_file(repo_root, entries, ".config/dotnet-tools.json")
    return {
        "profile": RELEASE_PROFILE,
        "projectLocks": _hash_named_inputs(inputs.project_locks),
        "resolverRoot": {
            "requestedPath": str(inputs.resolver_root),
            "resolvedPath": str(resolver_root),
        },
        "requiredManagedFiles": list(REQUIRED_GAME_DLLS),
        "dependencySet": dependency_set,
        "publicizedRoot": {
            "requestedPath": str(inputs.publicized_root),
            "resolvedPath": str(publicized_root),
        },
        "publicizedDlls": publicized_files,
        "publicizedProvenance": {
            **provenance,
            "dotnetVersion": dotnet_version,
        },
    }


def _run_dependency_scanner(
    repo_root: Path,
    resolver_root: Path,
    publicized_root: Path,
    dotnet_command: str,
    scratch: Path,
    environment: Mapping[str, str],
) -> dict[str, object]:
    project = scratch / "dependency-scanner"
    project.mkdir()
    for source in RELEASE_DEPENDENCY_SOURCES:
        shutil.copyfile(repo_root / source, project / Path(source).name)
    (project / "Program.cs").write_text(
        """using System.Text.Json;
using ONI_Together.HeadlessTests;

ReleaseDependencySet dependencySet = ReleaseDependencyClosure.Capture(
    args[0], args.Skip(2).ToArray());
ManagedAssemblyFile[] publicizedFiles = Directory
    .EnumerateFiles(args[1], "*_public.dll", SearchOption.TopDirectoryOnly)
    .Select(ReleaseDependencyClosure.InspectFile)
    .OrderBy(file => file.Path, StringComparer.Ordinal)
    .ToArray();
Console.Write(JsonSerializer.Serialize(new { dependencySet, publicizedFiles },
    new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
""",
        encoding="utf-8",
    )
    (project / "dependency-scanner.csproj").write_text(
        """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
</Project>
""",
        encoding="utf-8",
    )
    payload = _run_command(
        [
            dotnet_command,
            "run",
            "--project",
            str(project / "dependency-scanner.csproj"),
            "--configuration",
            "Release",
            "--",
            str(resolver_root),
            str(publicized_root),
            *REQUIRED_GAME_DLLS,
        ],
        environment=environment,
    )
    try:
        value = json.loads(payload.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as error:
        raise CandidateFreezeError(
            "release dependency scanner did not emit JSON") from error
    if not isinstance(value, dict):
        raise CandidateFreezeError(
            "release dependency scanner output is invalid")
    return value


def _replay_publicized_assemblies(
    repo_root: Path,
    resolver_root: Path,
    publicized_root: Path,
    dotnet_command: str,
    scratch: Path,
    environment: Mapping[str, str],
) -> dict[str, object]:
    tool_manifest = repo_root / ".config" / "dotnet-tools.json"
    manifest_payload = _read_regular_file_once(
        tool_manifest, "dotnet tool manifest")
    try:
        tool_config = json.loads(manifest_payload.decode("utf-8"))
        tool = tool_config["tools"][PUBLICIZER_PACKAGE_ID]
        version = tool["version"]
        commands = tool["commands"]
    except (KeyError, TypeError, UnicodeDecodeError,
            json.JSONDecodeError) as error:
        raise CandidateFreezeError(
            "locked assembly-publicizer tool entry is invalid") from error
    if commands != [PUBLICIZER_COMMAND] or not isinstance(version, str):
        raise CandidateFreezeError(
            "locked assembly-publicizer command/version is invalid")
    _run_command(
        [dotnet_command, "tool", "restore"],
        environment=environment,
        cwd=repo_root,
    )
    derived_root = scratch / "derived-publicized"
    derived_root.mkdir()
    invocations: list[dict[str, object]] = []
    for source_name, output_name in zip(
        PUBLICIZED_SOURCE_DLLS, REQUIRED_PUBLICIZED_DLLS, strict=True
    ):
        source = resolver_root / source_name
        expected = publicized_root / output_name
        derived = derived_root / output_name
        _run_command(
            [
                dotnet_command,
                "tool",
                "run",
                PUBLICIZER_COMMAND,
                "-o",
                str(derived),
                str(source),
            ],
            environment=environment,
            cwd=repo_root,
        )
        derived_payload = _read_regular_file_once(
            derived, f"derived publicized assembly {output_name}")
        expected_payload = _read_regular_file_once(
            expected, f"checked-in publicized assembly {output_name}")
        if derived_payload != expected_payload:
            raise CandidateFreezeError(
                "locked publicizer replay differs from checked-in bytes: "
                + output_name)
        invocations.append({
            "sourcePath": source_name,
            "sourceSha256": _sha256_file(source),
            "outputPath": output_name,
            "derivedSha256": "sha256:" + hashlib.sha256(
                derived_payload).hexdigest(),
            "checkedInSha256": "sha256:" + hashlib.sha256(
                expected_payload).hexdigest(),
            "byteIdentical": True,
            "metadataIdentityByteBound": True,
            "command": [
                "dotnet", "tool", "run", PUBLICIZER_COMMAND,
                "-o", f"<temporary>/{output_name}", source_name,
            ],
        })
    return {
        "kind": PUBLICIZED_PROVENANCE_KIND,
        "derivationVerified": True,
        "dotnetRollForward": "Major",
        "toolManifestSha256": "sha256:" + hashlib.sha256(
            manifest_payload).hexdigest(),
        "packageId": PUBLICIZER_PACKAGE_ID,
        "version": version,
        "command": PUBLICIZER_COMMAND,
        "invocations": invocations,
    }


def _attach_staged_paths(
    records: list[object], stage_directory: str
) -> None:
    for value in records:
        if not isinstance(value, dict):
            raise CandidateFreezeError(
                "release dependency file record is invalid")
        path = value.get("path")
        if not _is_portable_repo_path(path):
            raise CandidateFreezeError(
                "release dependency path is invalid")
        value["stagedPath"] = f"{stage_directory}/{path}"


def _stage_release_inputs(
    release_inputs: Mapping[str, object],
    inputs: _ReleaseCaptureInputs,
    staging: Path,
) -> None:
    dependency_set = release_inputs.get("dependencySet")
    dependency_files = dependency_set.get("files") \
        if isinstance(dependency_set, dict) else None
    _copy_release_records(
        dependency_files,
        inputs.resolver_root.resolve(strict=True),
        staging,
    )
    _copy_release_records(
        release_inputs.get("publicizedDlls"),
        inputs.publicized_root.resolve(strict=True),
        staging,
    )


def _copy_release_records(
    records: object, source_root: Path, staging: Path
) -> None:
    if not isinstance(records, list):
        raise CandidateFreezeError("release staged file set is invalid")
    for value in records:
        if not isinstance(value, dict):
            raise CandidateFreezeError("release staged file is invalid")
        raw_path = value.get("path")
        staged_path = value.get("stagedPath")
        if (not isinstance(raw_path, str) or
                not isinstance(staged_path, str)):
            raise CandidateFreezeError("release staged path is invalid")
        source = source_root.joinpath(*PurePosixPath(raw_path).parts)
        destination = staging.joinpath(*PurePosixPath(staged_path).parts)
        _require_exact_file_beneath(source_root, source)
        destination.parent.mkdir(parents=True, exist_ok=True)
        _require_file_record_identity(source, value)
        shutil.copyfile(source, destination)
        _require_file_record_identity(destination, value)


def _require_file_record_identity(
    path: Path, record: Mapping[str, object]
) -> None:
    if (not path.is_file() or path.stat().st_size != record.get("size") or
            _sha256_file(path) != record.get("sha256")):
        raise CandidateFreezeError(
            f"release staged file identity mismatch: {path}")


def _require_exact_dll_root(root: Path) -> None:
    for path in root.rglob("*.dll"):
        _require_exact_file_beneath(root, path)


def _require_exact_file_beneath(root: Path, path: Path) -> None:
    exact_root = root.resolve(strict=True)
    current = path
    while current != exact_root:
        if current.is_symlink():
            raise CandidateFreezeError(
                f"release input path contains a symlink: {path}")
        parent = current.parent
        if parent == current:
            raise CandidateFreezeError(
                f"release input escapes the exact resolver root: {path}")
        current = parent
    try:
        path.resolve(strict=True).relative_to(exact_root)
    except (OSError, ValueError) as error:
        raise CandidateFreezeError(
            f"release input escapes the exact resolver root: {path}") from error


def _require_captured_file(
    repo_root: Path,
    entries: Sequence[_TreeEntry],
    relative_path: str,
) -> None:
    matches = [entry for entry in entries if entry.path == relative_path]
    if len(matches) != 1 or matches[0].mode not in {"100644", "100755"}:
        raise CandidateFreezeError(
            f"release audit source is absent from captured tree: {relative_path}")
    payload = _read_regular_file_once(
        repo_root / relative_path, f"captured release source {relative_path}")
    actual = _git_object_id("sha1", "blob", payload)
    if len(matches[0].object_id) == 64:
        actual = _git_object_id("sha256", "blob", payload)
    if actual != matches[0].object_id:
        raise CandidateFreezeError(
            f"release audit source changed after capture: {relative_path}")


def _derive_release_input_contract(
    repo_root: Path,
) -> dict[str, tuple[str, ...] | bool]:
    """Derive the release allowlists from checked-in MSBuild declarations."""
    repo_root = repo_root.expanduser().absolute()
    props_root = _parse_msbuild_xml(
        repo_root / "Directory.Build.props")
    targets_root = _parse_msbuild_xml(
        repo_root / "Directory.Build.targets")

    properties: dict[str, str] = {}
    hint_paths: list[str] = []
    locked_projects: list[str] = []
    for element in props_root.iter():
        name = _xml_local_name(element.tag)
        text = (element.text or "").strip()
        if name in {
            "AssemblyNormal",
            "AssemblyFirstpassNormal",
            "AssemblyPublicized",
            "AssemblyFirstpassPublicized",
        }:
            if name in properties or not text:
                raise CandidateFreezeError(
                    f"MSBuild release property is missing/duplicate: {name}")
            properties[name] = text
        elif name == "HintPath" and text:
            hint_paths.append(text)
        elif name == "PropertyGroup":
            child_values = {
                _xml_local_name(child.tag):
                    (child.text or "").strip().lower()
                for child in element
            }
            if (
                child_values.get("RestorePackagesWithLockFile") == "true"
                and child_values.get("RestoreLockedMode") == "true"
            ):
                condition = element.attrib.get("Condition", "")
                locked_projects.extend(re.findall(
                    r"'\$\(MSBuildProjectName\)'\s*==\s*'([^']+)'",
                    condition,
                ))

    required_properties = {
        "AssemblyNormal",
        "AssemblyFirstpassNormal",
        "AssemblyPublicized",
        "AssemblyFirstpassPublicized",
    }
    if set(properties) != required_properties:
        raise CandidateFreezeError(
            "MSBuild normal/publicized assembly properties are incomplete")
    normal_dlls = tuple(
        _msbuild_path_basename(properties[name])
        for name in ("AssemblyNormal", "AssemblyFirstpassNormal")
    )
    publicized_dlls = tuple(
        _msbuild_path_basename(properties[name])
        for name in ("AssemblyPublicized", "AssemblyFirstpassPublicized")
    )

    direct_game_dlls: list[str] = []
    for value in hint_paths:
        normalized = value.replace("\\", "/")
        prefix = "$(GameLibsFolder)/"
        if normalized.startswith(prefix):
            direct_game_dlls.append(
                _msbuild_path_basename(normalized))
    game_dlls = tuple(dict.fromkeys(
        (*normal_dlls, *direct_game_dlls)))

    publicise_sources: list[str] = []
    publicise_mapping_declared = False
    publicizer_invocation_declared = False
    for element in targets_root.iter():
        name = _xml_local_name(element.tag)
        if name == "PubliciseAssemblies":
            raw = element.attrib.get("Include", "")
            publicise_sources.extend(
                item.strip()
                for item in raw.split(";")
                if item.strip()
            )
        if (
            name == "Target"
            and element.attrib.get("Name") == "Publicise"
        ):
            outputs = element.attrib.get("Outputs", "")
            publicise_mapping_declared = (
                "%(Filename)_public%(Extension)" in outputs)
            publicizer_invocation_declared = any(
                _xml_local_name(child.tag) == "Exec"
                and "assembly-publicizer" in child.attrib.get("Command", "")
                and "%(PubliciseAssembliesInputs.Filename)_public"
                in child.attrib.get("Command", "")
                for child in element
            )
    if (
        tuple(publicise_sources) != normal_dlls
        or not publicise_mapping_declared
        or not publicizer_invocation_declared
        or publicized_dlls != tuple(
            f"{Path(name).stem}_public{Path(name).suffix}"
            for name in normal_dlls
        )
    ):
        raise CandidateFreezeError(
            "MSBuild publicized assembly mapping is ambiguous or incomplete")

    project_locks = tuple(
        f"{project}/packages.lock.json"
        for project in locked_projects
    )
    declared_lock_files = tuple(sorted(
        path.relative_to(repo_root).as_posix()
        for path in repo_root.glob("*/packages.lock.json")
        if path.is_file()
    ))
    if (
        len(locked_projects) != len(set(locked_projects))
        or set(project_locks) != set(declared_lock_files)
    ):
        raise CandidateFreezeError(
            "MSBuild locked-project declarations and lock files disagree")

    return {
        "projectLocks": project_locks,
        "gameDlls": game_dlls,
        "publicizedDlls": publicized_dlls,
        "publicizedSourceDlls": normal_dlls,
        "publicizedMappingDeclared": True,
        "publicizedReplayDeclared": True,
    }


def _parse_msbuild_xml(path: Path) -> ElementTree.Element:
    try:
        return ElementTree.parse(path).getroot()
    except (OSError, ElementTree.ParseError) as error:
        raise CandidateFreezeError(
            f"MSBuild release contract is unreadable: {path}") from error


def _xml_local_name(value: str) -> str:
    return value.rsplit("}", 1)[-1]


def _msbuild_path_basename(value: str) -> str:
    normalized = value.replace("\\", "/").rstrip("/")
    name = normalized.rsplit("/", 1)[-1]
    if not name or not name.endswith(".dll"):
        raise CandidateFreezeError(
            f"MSBuild release DLL path is invalid: {value}")
    return name


def verify_candidate_archive(
    manifest_path: Path,
    archive_path: Path | None = None,
    *,
    temp_root: Path | None = None,
) -> str:
    """Verify one immutable manifest/archive snapshot and return its tree hash."""
    manifest_path = manifest_path.expanduser().absolute()
    manifest = _read_verified_manifest(manifest_path)
    if archive_path is None:
        archive_path = manifest_path.parent / ARCHIVE_NAME
    archive_path = archive_path.expanduser().absolute()
    if (
        archive_path.name != ARCHIVE_NAME
        or archive_path.parent != manifest_path.parent
    ):
        raise CandidateFreezeError(
            "candidate archive must be the manifest-bound sibling "
            f"{ARCHIVE_NAME}")

    expected_digest = _manifest_archive_digest(manifest)
    archive_record = manifest["archive"]
    expected_size = archive_record["size"]
    with _snapshot_regular_file(
        archive_path,
        prefix="candidate-archive-snapshot-",
        temp_root=temp_root,
    ) as (private_archive, actual_digest, actual_size):
        if actual_digest != expected_digest:
            raise CandidateFreezeError(
                "archive SHA-256 mismatch: "
                f"{actual_digest} != {expected_digest}")
        if actual_size != expected_size:
            raise CandidateFreezeError(
                f"archive size mismatch: {actual_size} != {expected_size}")
        try:
            verified_tree = _verify_archive_payload(
                manifest, private_archive, temp_root=temp_root)
            release_inputs = manifest.get("releaseInputs")
            if isinstance(release_inputs, dict):
                _verify_release_lock_payloads(
                    release_inputs, private_archive)
        except CandidateFreezeError:
            raise
        except (
            OSError,
            tarfile.TarError,
            ValueError,
            KeyError,
            TypeError,
        ) as error:
            raise CandidateFreezeError(
                f"candidate archive payload is invalid: {error}") from error
        return verified_tree


def _repository_root(repo: Path) -> Path:
    candidate = repo.expanduser().absolute()
    root = _git_text(candidate, ["rev-parse", "--show-toplevel"])
    result = Path(root).absolute()
    if not result.is_dir():
        raise CandidateFreezeError(f"invalid repository root: {result}")
    return result


def _capture_once(
    repo: Path,
    scratch: Path,
    base_head: str,
    real_objects: Path,
) -> _Capture:
    object_dir = scratch / "objects"
    object_dir.mkdir(parents=True, exist_ok=False)
    environment = dict(os.environ)
    environment.update({
        "GIT_INDEX_FILE": str(scratch / "index"),
        "GIT_OBJECT_DIRECTORY": str(object_dir),
        "GIT_ALTERNATE_OBJECT_DIRECTORIES": str(real_objects),
        "GIT_WORK_TREE": str(repo),
        "GIT_OPTIONAL_LOCKS": "0",
        "LC_ALL": "C",
    })
    _run_git(repo, ["read-tree", base_head], environment=environment)
    _run_git(repo, ["add", "-A", "--", "."], environment=environment)
    tree_hash = _git_text(
        repo, ["write-tree"], environment=environment)
    return _Capture(tree_hash=tree_hash, environment=environment)


def _tree_entries(
    repo: Path,
    environment: Mapping[str, str],
    tree_hash: str,
) -> list[_TreeEntry]:
    raw = _run_git(
        repo,
        ["ls-tree", "-r", "-z", "--full-tree", tree_hash],
        environment=environment,
    )
    entries: list[_TreeEntry] = []
    for record in raw.split(b"\0"):
        if not record:
            continue
        try:
            metadata, raw_path = record.split(b"\t", 1)
            mode, object_type, object_id = metadata.decode("ascii").split()
        except ValueError as error:
            raise CandidateFreezeError(
                "git ls-tree returned malformed data") from error
        entries.append(_TreeEntry(
            mode=mode,
            object_type=object_type,
            object_id=object_id,
            path=os.fsdecode(raw_path),
        ))
    entries.sort(key=lambda entry: os.fsencode(entry.path))
    if any(entry.object_type != "blob" for entry in entries):
        unsupported = [
            entry.path for entry in entries if entry.object_type != "blob"]
        raise CandidateFreezeError(
            "self-contained candidate archives do not support gitlinks: "
            + ", ".join(unsupported))
    return entries


def _tree_changes(
    repo: Path,
    environment: Mapping[str, str],
    base_head: str,
    tree_hash: str,
) -> list[dict[str, str]]:
    raw = _run_git(
        repo,
        [
            "diff-tree",
            "--no-commit-id",
            "--name-status",
            "--no-renames",
            "-r",
            "-z",
            base_head,
            tree_hash,
        ],
        environment=environment,
    )
    tokens = [token for token in raw.split(b"\0") if token]
    changes: list[dict[str, str]] = []
    index = 0
    while index < len(tokens):
        token = tokens[index]
        if b"\t" in token:
            raw_status, raw_path = token.split(b"\t", 1)
            index += 1
        else:
            if index + 1 >= len(tokens):
                raise CandidateFreezeError(
                    "git diff-tree returned malformed name-status data")
            raw_status, raw_path = token, tokens[index + 1]
            index += 2
        status = raw_status.decode("ascii")
        if status not in {"A", "D", "M", "T"}:
            raise CandidateFreezeError(
                f"unexpected candidate path status: {status}")
        changes.append({"status": status, "path": os.fsdecode(raw_path)})
    changes.sort(key=lambda change: os.fsencode(change["path"]))
    return changes


def _write_candidate_archive(
    repo: Path,
    environment: Mapping[str, str],
    entries: Sequence[_TreeEntry],
    archive_path: Path,
) -> dict[str, int]:
    blobs = _read_blobs(repo, environment, entries)
    with tarfile.open(
        archive_path,
        mode="w",
        format=tarfile.PAX_FORMAT,
        encoding="utf-8",
        errors="surrogateescape",
    ) as archive:
        for entry in entries:
            payload = blobs[entry.object_id]
            info = tarfile.TarInfo(entry.path)
            info.mtime = 0
            info.uid = 0
            info.gid = 0
            info.uname = ""
            info.gname = ""
            info.pax_headers = {}
            if entry.mode == "120000":
                info.type = tarfile.SYMTYPE
                info.mode = 0o777
                info.size = 0
                info.linkname = os.fsdecode(payload)
                archive.addfile(info)
            elif entry.mode in {"100644", "100755"}:
                info.type = tarfile.REGTYPE
                info.mode = 0o755 if entry.mode == "100755" else 0o644
                info.size = len(payload)
                archive.addfile(info, io.BytesIO(payload))
            else:
                raise CandidateFreezeError(
                    f"unsupported Git file mode {entry.mode}: {entry.path}")
    return {object_id: len(payload) for object_id, payload in blobs.items()}


def _read_blobs(
    repo: Path,
    environment: Mapping[str, str],
    entries: Sequence[_TreeEntry],
) -> dict[str, bytes]:
    object_ids = list(dict.fromkeys(entry.object_id for entry in entries))
    if not object_ids:
        return {}
    process = subprocess.Popen(
        ["git", "-C", str(repo), "cat-file", "--batch"],
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        env=dict(environment),
    )
    if process.stdin is None or process.stdout is None:
        process.kill()
        raise CandidateFreezeError("could not open git cat-file pipes")
    blobs: dict[str, bytes] = {}
    try:
        for expected_id in object_ids:
            process.stdin.write(expected_id.encode("ascii") + b"\n")
            process.stdin.flush()
            header = process.stdout.readline().rstrip(b"\n")
            fields = header.split()
            if len(fields) != 3 or fields[1] != b"blob":
                raise CandidateFreezeError(
                    f"candidate object is not a blob: {header!r}")
            size = int(fields[2])
            payload = process.stdout.read(size)
            terminator = process.stdout.read(1)
            if len(payload) != size or terminator != b"\n":
                raise CandidateFreezeError(
                    f"truncated candidate blob: {expected_id}")
            blobs[expected_id] = payload
        process.stdin.close()
        return_code = process.wait()
        if return_code != 0:
            stderr = process.stderr.read() if process.stderr else b""
            raise CandidateFreezeError(
                "git cat-file failed: "
                + stderr.decode("utf-8", errors="replace").strip())
    finally:
        if process.poll() is None:
            process.kill()
            process.wait()
        if process.stdin is not None and not process.stdin.closed:
            process.stdin.close()
        if process.stdout is not None:
            process.stdout.close()
        if process.stderr is not None:
            process.stderr.close()
    return blobs


def _read_verified_manifest(
    manifest_path: Path,
) -> dict[str, object]:
    if manifest_path.name != MANIFEST_NAME:
        raise CandidateFreezeError(
            f"candidate manifest must be named {MANIFEST_NAME}")
    payload = _read_regular_file_once(
        manifest_path, "candidate manifest")
    _verify_manifest_sidecar(manifest_path, payload)
    try:
        manifest = json.loads(payload.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as error:
        raise CandidateFreezeError(
            "candidate manifest is not valid UTF-8 JSON") from error
    if not isinstance(manifest, dict):
        raise CandidateFreezeError(
            "candidate manifest must be a JSON object")
    _validate_manifest_schema(manifest)
    if _canonical_json(manifest) != payload:
        raise CandidateFreezeError(
            "candidate manifest JSON encoding is not canonical")
    return manifest


def _validate_manifest_schema(
    manifest: Mapping[str, object],
) -> None:
    required_top_level = {
        "schemaVersion",
        "kind",
        "baseHead",
        "objectFormat",
        "treeHash",
        "treeHashFirst",
        "treeHashSecond",
        "canonicalIdentity",
        "identityPolicy",
        "changes",
        "candidateFiles",
        "inputs",
        "archive",
    }
    actual_top_level = frozenset(manifest)
    if actual_top_level not in {
        frozenset(required_top_level),
        frozenset(required_top_level | {"releaseInputs"}),
    }:
        raise CandidateFreezeError(
            "candidate manifest top-level fields are unsupported")
    if (
        type(manifest.get("schemaVersion")) is not int
        or manifest.get("schemaVersion") != MANIFEST_SCHEMA_VERSION
        or manifest.get("kind") != MANIFEST_KIND
    ):
        raise CandidateFreezeError(
            "candidate manifest schema/kind is unsupported")

    object_format = manifest.get("objectFormat")
    if object_format not in {"sha1", "sha256"}:
        raise CandidateFreezeError(
            "candidate manifest object format is invalid")
    digest_length = 40 if object_format == "sha1" else 64
    for name in (
        "baseHead",
        "treeHash",
        "treeHashFirst",
        "treeHashSecond",
    ):
        if not _is_lower_hex(manifest.get(name), digest_length):
            raise CandidateFreezeError(
                f"candidate manifest {name} is invalid")

    tree_hash = manifest["treeHash"]
    if (
        manifest["treeHashFirst"] != tree_hash
        or manifest["treeHashSecond"] != tree_hash
    ):
        raise CandidateFreezeError(
            "candidate manifest independent tree capture pair disagrees")
    canonical_identity = manifest.get("canonicalIdentity")
    if canonical_identity != {
        "kind": "git-tree",
        "value": tree_hash,
    }:
        raise CandidateFreezeError(
            "candidate manifest canonical identity is invalid")
    if manifest.get("identityPolicy") != {
        "treeHashIsCanonical": True,
        "archiveAndManifestSha256AreArtifactChecksums": True,
        "reason": IDENTITY_POLICY_REASON,
    }:
        raise CandidateFreezeError(
            "candidate manifest identity policy is invalid")

    changes = _validate_changes(manifest.get("changes"))
    files = _validate_candidate_files(
        manifest.get("candidateFiles"), object_format)
    _validate_change_file_consistency(changes, files)

    inputs = manifest.get("inputs")
    if not isinstance(inputs, dict) or set(inputs) != {
        "toolLocks", "externalDlls"
    }:
        raise CandidateFreezeError(
            "candidate manifest external input groups are invalid")
    _validate_named_input_records(
        inputs["toolLocks"], "inputs.toolLocks")
    _validate_named_input_records(
        inputs["externalDlls"], "inputs.externalDlls")

    archive = manifest.get("archive")
    if not isinstance(archive, dict) or set(archive) != {
        "path",
        "format",
        "normalizedMtime",
        "sha256",
        "size",
        "verifiedTreeHash",
    }:
        raise CandidateFreezeError(
            "candidate manifest archive metadata is invalid")
    if (
        archive.get("path") != ARCHIVE_NAME
        or archive.get("format") != "tar"
        or type(archive.get("normalizedMtime")) is not int
        or archive.get("normalizedMtime") != 0
        or type(archive.get("size")) is not int
        or archive["size"] < 0
        or archive.get("verifiedTreeHash") != tree_hash
        or not _is_sha256(archive.get("sha256"))
    ):
        raise CandidateFreezeError(
            "candidate manifest archive metadata is invalid")

    if "releaseInputs" in manifest:
        _validate_release_inputs_schema(manifest["releaseInputs"])


def _validate_changes(value: object) -> dict[str, str]:
    if not isinstance(value, list):
        raise CandidateFreezeError(
            "candidate manifest change list is invalid")
    result: dict[str, str] = {}
    observed_order: list[str] = []
    for record in value:
        if not isinstance(record, dict) or set(record) != {
            "status", "path"
        }:
            raise CandidateFreezeError(
                "candidate manifest change record is invalid")
        status = record.get("status")
        path = record.get("path")
        if (
            status not in {"A", "D", "M", "T"}
            or not _is_portable_repo_path(path)
            or path in result
        ):
            raise CandidateFreezeError(
                "candidate manifest change identity is invalid")
        result[path] = status
        observed_order.append(path)
    if observed_order != sorted(observed_order, key=os.fsencode):
        raise CandidateFreezeError(
            "candidate manifest changes are not canonically ordered")
    return result


def _validate_candidate_files(
    value: object,
    object_format: str,
) -> dict[str, Mapping[str, object]]:
    if not isinstance(value, list):
        raise CandidateFreezeError(
            "candidate manifest file list is invalid")
    digest_length = 40 if object_format == "sha1" else 64
    result: dict[str, Mapping[str, object]] = {}
    observed_order: list[str] = []
    for record in value:
        if not isinstance(record, dict) or set(record) != {
            "path", "mode", "type", "objectId", "size", "status"
        }:
            raise CandidateFreezeError(
                "candidate manifest file record is invalid")
        path = record.get("path")
        if (
            not _is_portable_repo_path(path)
            or path in result
            or record.get("mode") not in {"100644", "100755", "120000"}
            or record.get("type") != "blob"
            or not _is_lower_hex(record.get("objectId"), digest_length)
            or type(record.get("size")) is not int
            or record["size"] < 0
            or record.get("status") not in {"=", "A", "M", "T"}
        ):
            raise CandidateFreezeError(
                "candidate manifest file identity is invalid")
        result[path] = record
        observed_order.append(path)
    if observed_order != sorted(observed_order, key=os.fsencode):
        raise CandidateFreezeError(
            "candidate manifest files are not canonically ordered")
    file_paths = set(result)
    for path in file_paths:
        parent = PurePosixPath(path).parent
        while str(parent) != ".":
            if parent.as_posix() in file_paths:
                raise CandidateFreezeError(
                    "candidate manifest has a file/directory path collision")
            parent = parent.parent
    return result


def _validate_change_file_consistency(
    changes: Mapping[str, str],
    files: Mapping[str, Mapping[str, object]],
) -> None:
    for path, status in changes.items():
        if status == "D":
            if path in files:
                raise CandidateFreezeError(
                    "deleted candidate path remains in the file list")
        elif path not in files or files[path].get("status") != status:
            raise CandidateFreezeError(
                "candidate change/file status binding is inconsistent")
    for path, record in files.items():
        expected = changes.get(path, "=")
        if record.get("status") != expected:
            raise CandidateFreezeError(
                "candidate file status is not bound to the change list")


def _validate_named_input_records(
    value: object,
    field: str,
) -> dict[str, Mapping[str, object]]:
    if not isinstance(value, list):
        raise CandidateFreezeError(
            f"candidate manifest {field} is invalid")
    result: dict[str, Mapping[str, object]] = {}
    observed_names: list[str] = []
    for record in value:
        if not isinstance(record, dict) or set(record) != {
            "name", "sha256", "size"
        }:
            raise CandidateFreezeError(
                f"candidate manifest {field} record is invalid")
        name = record.get("name")
        if (
            not isinstance(name, str)
            or not name
            or "\0" in name
            or name in result
            or not _is_sha256(record.get("sha256"))
            or type(record.get("size")) is not int
            or record["size"] < 0
        ):
            raise CandidateFreezeError(
                f"candidate manifest {field} identity is invalid")
        result[name] = record
        observed_names.append(name)
    if observed_names != sorted(observed_names):
        raise CandidateFreezeError(
            f"candidate manifest {field} is not canonically ordered")
    return result


def _validate_release_inputs_schema(value: object) -> None:
    if not isinstance(value, dict) or set(value) != {
        "profile",
        "projectLocks",
        "resolverRoot",
        "requiredManagedFiles",
        "dependencySet",
        "publicizedRoot",
        "publicizedDlls",
        "publicizedProvenance",
    } or value.get("profile") != RELEASE_PROFILE:
        raise CandidateFreezeError(
            "candidate strict release input schema/profile is invalid")
    locks = _validate_named_input_records(
        value["projectLocks"], "releaseInputs.projectLocks")
    if set(locks) != set(REQUIRED_PROJECT_LOCKS):
        raise CandidateFreezeError(
            "candidate strict release lock set is incomplete")
    _validate_resolver_root(value["resolverRoot"], "resolverRoot")
    _validate_resolver_root(value["publicizedRoot"], "publicizedRoot")
    if value["requiredManagedFiles"] != list(REQUIRED_GAME_DLLS):
        raise CandidateFreezeError(
            "candidate required managed file set is invalid")
    dependency_set = value["dependencySet"]
    if not isinstance(dependency_set, dict) or set(dependency_set) != {
        "digest", "files"
    } or not _is_sha256(dependency_set.get("digest")):
        raise CandidateFreezeError(
            "candidate dependency set identity is invalid")
    dependency_files = _validate_managed_file_records(
        dependency_set["files"], RESOLVER_STAGE_DIRECTORY)
    if not set(REQUIRED_GAME_DLLS).issubset(dependency_files):
        raise CandidateFreezeError(
            "candidate dependency closure omits configured references")
    for record in dependency_files.values():
        dependencies = record.get("dependencies")
        if (not isinstance(dependencies, list) or
                not set(dependencies).issubset(dependency_files)):
            raise CandidateFreezeError(
                "candidate dependency closure is not closed")
    publicized = _validate_managed_file_records(
        value["publicizedDlls"], PUBLICIZED_STAGE_DIRECTORY)
    if set(publicized) != set(REQUIRED_PUBLICIZED_DLLS):
        raise CandidateFreezeError(
            "candidate publicized assembly set is invalid")
    _validate_publicized_provenance(
        value["publicizedProvenance"], dependency_files, publicized)


def _validate_resolver_root(value: object, field: str) -> None:
    if not isinstance(value, dict) or set(value) != {
        "requestedPath", "resolvedPath"
    } or any(not isinstance(value[name], str) or not value[name]
             for name in value):
        raise CandidateFreezeError(
            f"candidate {field} identity is invalid")


def _validate_managed_file_records(
    value: object, stage_directory: str
) -> dict[str, Mapping[str, object]]:
    if not isinstance(value, list):
        raise CandidateFreezeError(
            "candidate managed dependency records are invalid")
    result: dict[str, Mapping[str, object]] = {}
    for record in value:
        if not isinstance(record, dict) or set(record) != {
            "path", "sha256", "size", "assemblyIdentity", "mvid",
            "references", "dependencies", "stagedPath",
        }:
            raise CandidateFreezeError(
                "candidate managed dependency record is invalid")
        path = record.get("path")
        identity = record.get("assemblyIdentity")
        if (not _is_portable_repo_path(path) or path in result or
                record.get("stagedPath") != f"{stage_directory}/{path}" or
                not _is_sha256(record.get("sha256")) or
                type(record.get("size")) is not int or record["size"] < 0 or
                not _is_guid(record.get("mvid")) or
                not _is_assembly_identity(identity) or
                not _is_identity_list(record.get("references")) or
                not _is_path_list(record.get("dependencies"))):
            raise CandidateFreezeError(
                "candidate managed dependency identity is invalid")
        result[str(path)] = record
    if list(result) != sorted(result):
        raise CandidateFreezeError(
            "candidate managed dependency set is not canonically ordered")
    return result


def _is_assembly_identity(value: object) -> bool:
    return isinstance(value, dict) and set(value) == {
        "fullName", "name", "version", "culture", "publicKeyToken"
    } and all(isinstance(item, str) and item for item in value.values())


def _is_identity_list(value: object) -> bool:
    return (isinstance(value, list) and all(
        _is_assembly_identity(item) for item in value) and
        [item["fullName"] for item in value] == sorted(
            item["fullName"] for item in value))


def _is_path_list(value: object) -> bool:
    return (isinstance(value, list) and
            all(_is_portable_repo_path(item) for item in value) and
            value == sorted(value))


def _is_guid(value: object) -> bool:
    return (isinstance(value, str) and
            re.fullmatch(
                r"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-"
                r"[0-9a-f]{4}-[0-9a-f]{12}", value) is not None)


def _validate_publicized_provenance(
    value: object,
    dependency_files: Mapping[str, Mapping[str, object]],
    publicized_files: Mapping[str, Mapping[str, object]],
) -> None:
    if not isinstance(value, dict) or set(value) != {
        "kind", "derivationVerified", "dotnetRollForward",
        "toolManifestSha256", "packageId", "version", "command",
        "invocations", "dotnetVersion",
    } or value.get("kind") != PUBLICIZED_PROVENANCE_KIND or value.get(
        "derivationVerified") is not True or value.get(
        "dotnetRollForward") != "Major" or value.get(
        "packageId") != PUBLICIZER_PACKAGE_ID or value.get(
        "command") != PUBLICIZER_COMMAND or not _is_sha256(
        value.get("toolManifestSha256")) or not isinstance(
        value.get("version"), str) or not isinstance(
        value.get("dotnetVersion"), str):
        raise CandidateFreezeError(
            "candidate publicized derivation provenance is invalid")
    invocations = value.get("invocations")
    if not isinstance(invocations, list) or len(invocations) != len(
        REQUIRED_PUBLICIZED_DLLS
    ):
        raise CandidateFreezeError(
            "candidate publicized replay inventory is invalid")
    for index, invocation in enumerate(invocations):
        if not isinstance(invocation, dict) or set(invocation) != {
            "sourcePath", "sourceSha256", "outputPath", "derivedSha256",
            "checkedInSha256", "byteIdentical",
            "metadataIdentityByteBound", "command",
        } or invocation.get("sourcePath") != PUBLICIZED_SOURCE_DLLS[
            index] or invocation.get("outputPath") != REQUIRED_PUBLICIZED_DLLS[
            index] or invocation.get("byteIdentical") is not True or invocation.get(
            "metadataIdentityByteBound") is not True or invocation.get(
            "derivedSha256") != invocation.get("checkedInSha256") or any(
            not _is_sha256(invocation.get(field)) for field in (
                "sourceSha256", "derivedSha256", "checkedInSha256")):
            raise CandidateFreezeError(
                "candidate publicized replay evidence is invalid")
        source_path = PUBLICIZED_SOURCE_DLLS[index]
        output_path = REQUIRED_PUBLICIZED_DLLS[index]
        if (invocation.get("sourceSha256") !=
                dependency_files[source_path].get("sha256") or
                invocation.get("derivedSha256") !=
                publicized_files[output_path].get("sha256")):
            raise CandidateFreezeError(
                "candidate publicized replay is not byte-bound to its "
                "dependency records")


def _is_lower_hex(value: object, length: int) -> bool:
    return (
        isinstance(value, str)
        and len(value) == length
        and all(character in "0123456789abcdef" for character in value)
    )


def _is_sha256(value: object) -> bool:
    return (
        isinstance(value, str)
        and value.startswith("sha256:")
        and _is_lower_hex(value.removeprefix("sha256:"), 64)
    )


def _is_portable_repo_path(value: object) -> bool:
    if (
        not isinstance(value, str)
        or not value
        or value.startswith("/")
        or "\\" in value
        or ":" in value
        or "\0" in value
    ):
        return False
    try:
        value.encode("utf-8")
    except UnicodeEncodeError:
        return False
    path = PurePosixPath(value)
    if path.is_absolute() or path.as_posix() != value:
        return False
    reserved = {
        "CON", "PRN", "AUX", "NUL",
        *(f"COM{index}" for index in range(1, 10)),
        *(f"LPT{index}" for index in range(1, 10)),
    }
    for part in path.parts:
        if (
            part in {"", ".", ".."}
            or part.endswith((" ", "."))
            or part.split(".", 1)[0].upper() in reserved
        ):
            return False
    return True


def _verify_archive_payload(
    manifest: Mapping[str, object],
    archive_path: Path,
    *,
    temp_root: Path | None = None,
) -> str:
    _validate_manifest_schema(manifest)
    tree_hash = str(manifest["treeHash"])
    object_format = str(manifest["objectFormat"])
    raw_files = manifest["candidateFiles"]
    if not isinstance(raw_files, list):
        raise CandidateFreezeError("candidate manifest file list is invalid")
    expected = {
        str(value["path"]): value
        for value in raw_files
        if isinstance(value, dict)
    }
    normalized_mtime = manifest["archive"]["normalizedMtime"]

    observed_payloads: dict[str, bytes] = {}
    observed_names: list[str] = []
    with tarfile.open(
        archive_path,
        mode="r:",
        encoding="utf-8",
        errors="surrogateescape",
    ) as archive:
        for member in archive.getmembers():
            if (
                not _is_portable_repo_path(member.name)
                or member.name in observed_payloads
                or member.name not in expected
            ):
                raise CandidateFreezeError(
                    f"archive contains unexpected/duplicate path: {member.name}")
            record = expected[member.name]
            mode = record["mode"]
            if (
                member.mtime != normalized_mtime
                or member.uid != 0
                or member.gid != 0
                or member.uname != ""
                or member.gname != ""
            ):
                raise CandidateFreezeError(
                    f"archive member metadata is not normalized: {member.name}")
            if mode == "120000":
                if (
                    member.type != tarfile.SYMTYPE
                    or member.mode != 0o777
                    or member.size != 0
                ):
                    raise CandidateFreezeError(
                        f"archive symlink mode mismatch: {member.name}")
                payload = os.fsencode(member.linkname)
            else:
                expected_mode = 0o755 if mode == "100755" else 0o644
                if (
                    member.type != tarfile.REGTYPE
                    or member.mode != expected_mode
                    or member.size != record["size"]
                ):
                    raise CandidateFreezeError(
                        f"archive file mode mismatch: {member.name}")
                extracted = archive.extractfile(member)
                if extracted is None:
                    raise CandidateFreezeError(
                        f"archive file is unreadable: {member.name}")
                payload = extracted.read()
            object_id = _git_object_id(
                object_format, "blob", payload)
            if object_id != record["objectId"]:
                raise CandidateFreezeError(
                    f"archive blob mismatch: {member.name}")
            if len(payload) != record.get("size"):
                raise CandidateFreezeError(
                    f"archive size mismatch: {member.name}")
            observed_payloads[member.name] = payload
            observed_names.append(member.name)
    expected_names = [str(value["path"]) for value in raw_files]
    if observed_names != expected_names:
        raise CandidateFreezeError(
            "archive member order is not canonical")
    missing = sorted(set(expected) - set(observed_payloads))
    if missing:
        raise CandidateFreezeError(
            "archive is missing candidate paths: " + ", ".join(missing))

    reconstructed = _reconstruct_tree_hash(
        object_format,
        expected,
        observed_payloads,
        temp_root=temp_root,
    )
    if reconstructed != tree_hash:
        raise CandidateFreezeError(
            f"archive tree mismatch: {reconstructed} != {tree_hash}")
    return reconstructed


def _reconstruct_tree_hash(
    object_format: str,
    entries: Mapping[str, Mapping[str, object]],
    payloads: Mapping[str, bytes],
    *,
    temp_root: Path | None,
) -> str:
    with tempfile.TemporaryDirectory(
        prefix="candidate-verify-", dir=temp_root
    ) as temporary:
        root = Path(temporary)
        bare = root / "objects.git"
        init = ["git", "init", "--bare", "--quiet"]
        if object_format == "sha256":
            init.append("--object-format=sha256")
        init.append(str(bare))
        _run_command(init)
        object_dir = bare / "objects"
        index_data = bytearray()
        for path in sorted(entries, key=os.fsencode):
            record = entries[path]
            mode = str(record["mode"])
            payload = payloads[path]
            object_id = _git_object_id(
                object_format, "blob", payload)
            _write_loose_object(object_dir, object_id, "blob", payload)
            index_data.extend(
                f"{mode} {object_id}\t".encode("ascii"))
            index_data.extend(os.fsencode(path))
            index_data.append(0)
        environment = dict(os.environ)
        environment.update({
            "GIT_INDEX_FILE": str(root / "index"),
            "GIT_OPTIONAL_LOCKS": "0",
            "LC_ALL": "C",
        })
        if index_data:
            _run_git(
                bare,
                ["update-index", "-z", "--index-info"],
                environment=environment,
                input_data=bytes(index_data),
            )
        else:
            _run_git(
                bare,
                ["read-tree", "--empty"],
                environment=environment,
            )
        return _git_text(
            bare, ["write-tree"], environment=environment)


def _write_loose_object(
    object_dir: Path,
    object_id: str,
    object_type: str,
    payload: bytes,
) -> None:
    raw = (
        object_type.encode("ascii")
        + b" "
        + str(len(payload)).encode("ascii")
        + b"\0"
        + payload
    )
    target = object_dir / object_id[:2] / object_id[2:]
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_bytes(zlib.compress(raw))


def _git_object_id(
    object_format: str,
    object_type: str,
    payload: bytes,
) -> str:
    raw = (
        object_type.encode("ascii")
        + b" "
        + str(len(payload)).encode("ascii")
        + b"\0"
        + payload
    )
    digest = hashlib.sha1 if object_format == "sha1" else hashlib.sha256
    return digest(raw).hexdigest()


def _hash_named_inputs(
    values: Sequence[tuple[str, Path]],
) -> list[dict[str, object]]:
    result: list[dict[str, object]] = []
    seen: set[str] = set()
    for name, path in values:
        if not name or name in seen:
            raise CandidateFreezeError(
                f"duplicate/empty external input name: {name!r}")
        seen.add(name)
        candidate = path.expanduser().absolute()
        if not candidate.is_file():
            raise CandidateFreezeError(
                f"external input is not a file: {candidate}")
        result.append({
            "name": name,
            "sha256": _sha256_file(candidate),
            "size": candidate.stat().st_size,
        })
    return sorted(result, key=lambda value: str(value["name"]))


def _verify_release_lock_payloads(
    release_inputs: Mapping[str, object],
    archive_path: Path,
) -> None:
    raw_locks = release_inputs.get("projectLocks")
    if not isinstance(raw_locks, list):
        raise CandidateFreezeError("release project lock inputs are invalid")
    expected = {
        str(item["name"]): (str(item["sha256"]), int(item["size"]))
        for item in raw_locks
        if isinstance(item, dict)
        and isinstance(item.get("name"), str)
        and isinstance(item.get("sha256"), str)
        and isinstance(item.get("size"), int)
    }
    if set(expected) != set(REQUIRED_PROJECT_LOCKS):
        raise CandidateFreezeError(
            "release project lock set is incomplete or unexpected")
    with tarfile.open(archive_path, mode="r:") as archive:
        for name in REQUIRED_PROJECT_LOCKS:
            try:
                member = archive.getmember(name)
            except KeyError as error:
                raise CandidateFreezeError(
                    f"release project lock is absent from source tree: {name}"
                ) from error
            if member.type != tarfile.REGTYPE:
                raise CandidateFreezeError(
                    f"release project lock is not a regular file: {name}")
            extracted = archive.extractfile(member)
            if extracted is None:
                raise CandidateFreezeError(
                    f"release project lock is not a regular file: {name}")
            payload = extracted.read()
            actual = (
                "sha256:" + hashlib.sha256(payload).hexdigest(),
                len(payload),
            )
            if actual != expected[name]:
                raise CandidateFreezeError(
                    "release project lock changed during capture or is not "
                    f"bound to the candidate tree: {name}")


def _manifest_archive_digest(manifest: Mapping[str, object]) -> str:
    archive = manifest.get("archive")
    if not isinstance(archive, dict) or not isinstance(
        archive.get("sha256"), str
    ):
        raise CandidateFreezeError("candidate manifest lacks archive digest")
    return archive["sha256"]


def _verify_manifest_sidecar(
    manifest_path: Path,
    manifest_payload: bytes | None = None,
) -> None:
    sidecar = manifest_path.parent / MANIFEST_DIGEST_NAME
    try:
        sidecar_payload = _read_regular_file_once(
            sidecar, "candidate manifest digest")
    except CandidateFreezeError as error:
        raise CandidateFreezeError(
            f"candidate manifest digest is unavailable: {sidecar}") from error
    try:
        sidecar_text = sidecar_payload.decode("ascii")
    except UnicodeDecodeError as error:
        raise CandidateFreezeError(
            "candidate manifest digest sidecar is malformed") from error
    fields = sidecar_text.split()
    if (
        manifest_path.name != MANIFEST_NAME
        or len(fields) != 2
        or fields[1] != MANIFEST_NAME
    ):
        raise CandidateFreezeError(
            "candidate manifest digest sidecar is malformed")
    expected = fields[0]
    if len(expected) != 64 or any(
        character not in "0123456789abcdef" for character in expected
    ):
        raise CandidateFreezeError(
            "candidate manifest digest sidecar is malformed")
    expected_sidecar = f"{expected}  {MANIFEST_NAME}\n".encode("ascii")
    if sidecar_payload != expected_sidecar:
        raise CandidateFreezeError(
            "candidate manifest digest sidecar is malformed")
    if manifest_payload is None:
        manifest_payload = _read_regular_file_once(
            manifest_path, "candidate manifest")
    actual = hashlib.sha256(manifest_payload).hexdigest()
    if actual != expected:
        raise CandidateFreezeError(
            f"manifest SHA-256 mismatch: sha256:{actual} != sha256:{expected}")


def _read_regular_file_once(path: Path, subject: str) -> bytes:
    flags = os.O_RDONLY
    flags |= getattr(os, "O_BINARY", 0)
    flags |= getattr(os, "O_CLOEXEC", 0)
    flags |= getattr(os, "O_NOFOLLOW", 0)
    flags |= getattr(os, "O_NONBLOCK", 0)
    try:
        descriptor = os.open(path, flags)
    except OSError as error:
        raise CandidateFreezeError(
            f"{subject} is unavailable or not a regular file: {path}"
        ) from error
    try:
        metadata = os.fstat(descriptor)
        if not stat.S_ISREG(metadata.st_mode):
            raise CandidateFreezeError(
                f"{subject} is unavailable or not a regular file: {path}")
        with os.fdopen(descriptor, "rb", closefd=False) as source:
            return source.read()
    finally:
        os.close(descriptor)


@contextmanager
def _snapshot_regular_file(
    source_path: Path,
    *,
    prefix: str,
    temp_root: Path | None,
) -> Iterator[tuple[Path, str, int]]:
    """Read one source descriptor once, then expose only private exact bytes."""
    with tempfile.TemporaryDirectory(
        prefix=prefix, dir=temp_root
    ) as temporary:
        private_path = Path(temporary) / "snapshot"
        flags = os.O_RDONLY
        flags |= getattr(os, "O_BINARY", 0)
        flags |= getattr(os, "O_CLOEXEC", 0)
        flags |= getattr(os, "O_NOFOLLOW", 0)
        flags |= getattr(os, "O_NONBLOCK", 0)
        try:
            source_descriptor = os.open(source_path, flags)
        except OSError as error:
            raise CandidateFreezeError(
                "candidate archive is unavailable or not a regular file: "
                f"{source_path}") from error
        digest = hashlib.sha256()
        size = 0
        try:
            metadata = os.fstat(source_descriptor)
            if not stat.S_ISREG(metadata.st_mode):
                raise CandidateFreezeError(
                    "candidate archive is unavailable or not a regular file: "
                    f"{source_path}")
            with os.fdopen(
                source_descriptor, "rb", closefd=False
            ) as source, private_path.open("xb") as destination:
                while chunk := source.read(1024 * 1024):
                    digest.update(chunk)
                    size += len(chunk)
                    destination.write(chunk)
        finally:
            os.close(source_descriptor)
        yield (
            private_path,
            "sha256:" + digest.hexdigest(),
            size,
        )


def _path_lexists(path: Path) -> bool:
    return os.path.lexists(os.fspath(path))


def _require_path_outside_directory(
    candidate: Path,
    directory: Path,
    candidate_label: str,
    directory_label: str,
) -> None:
    """Reject lexical or resolved containment before any target write."""
    try:
        contained = _path_is_within_directory(candidate, directory)
    except (OSError, RuntimeError) as error:
        raise CandidateFreezeError(
            f"cannot safely resolve {candidate_label}: {candidate}"
        ) from error
    if contained:
        raise CandidateFreezeError(
            f"{candidate_label} must be outside {directory_label}: "
            f"{candidate}"
        )


def _path_is_within_directory(
    candidate: Path,
    directory: Path,
) -> bool:
    """Check both lexical and filesystem-resolved directory containment."""
    candidate_absolute = candidate.expanduser().absolute()
    directory_absolute = directory.expanduser().absolute()
    candidate_lexical = Path(os.path.normpath(
        os.fspath(candidate_absolute)))
    directory_lexical = Path(os.path.normpath(
        os.fspath(directory_absolute)))
    if _same_path_or_descendant(candidate_lexical, directory_lexical):
        return True

    # Resolve the original, non-normalized path so a symlink followed by ".."
    # cannot hide the target's actual filesystem location.
    candidate_resolved = candidate_absolute.resolve(strict=False)
    directory_resolved = directory_absolute.resolve(strict=True)
    if _same_path_or_descendant(candidate_resolved, directory_resolved):
        return True

    # Path string comparisons do not account for case-insensitive filesystems.
    # Walking existing ancestors and comparing identities closes that gap for a
    # not-yet-created descendant.
    for candidate_variant in (candidate_absolute, candidate_resolved):
        current = candidate_variant
        while True:
            try:
                os.stat(current)
            except (FileNotFoundError, NotADirectoryError):
                pass
            else:
                if os.path.samefile(current, directory_resolved):
                    return True
            if current.parent == current:
                break
            current = current.parent
    return False


def _same_path_or_descendant(candidate: Path, directory: Path) -> bool:
    return candidate == directory or directory in candidate.parents


def _publish_directory_no_replace(
    staging: Path,
    destination: Path,
) -> None:
    """Atomically publish a directory, failing if any target entry exists."""
    staging = staging.absolute()
    destination = destination.absolute()
    if staging.parent != destination.parent:
        raise CandidateFreezeError(
            "atomic candidate publication requires a shared parent directory")
    try:
        staging_state = os.lstat(staging)
    except OSError as error:
        raise CandidateFreezeError(
            f"candidate staging directory is unavailable: {staging}"
        ) from error
    if not stat.S_ISDIR(staging_state.st_mode):
        raise CandidateFreezeError(
            f"candidate staging path is not a directory: {staging}")
    if _path_lexists(destination):
        raise CandidateFreezeError(
            f"candidate output already exists: {destination}")

    _rename_directory_noreplace(staging, destination)
    try:
        published_state = os.lstat(destination)
    except OSError as error:
        raise CandidateFreezeError(
            "candidate publication target disappeared after atomic rename"
        ) from error
    if (
        not stat.S_ISDIR(published_state.st_mode)
        or (
            staging_state.st_ino
            and published_state.st_ino
            and (
                staging_state.st_dev,
                staging_state.st_ino,
            ) != (
                published_state.st_dev,
                published_state.st_ino,
            )
        )
    ):
        raise CandidateFreezeError(
            "candidate publication target identity changed unexpectedly")


def _rename_directory_noreplace(
    source: Path,
    destination: Path,
) -> None:
    system = platform.system()
    if system == "Darwin":
        library = ctypes.CDLL(None, use_errno=True)
        try:
            rename = library.renamex_np
        except AttributeError as error:
            raise CandidateFreezeError(
                "atomic no-replace publication is unavailable on macOS"
            ) from error
        rename.argtypes = [
            ctypes.c_char_p,
            ctypes.c_char_p,
            ctypes.c_uint,
        ]
        rename.restype = ctypes.c_int
        # <stdio.h>: RENAME_EXCL fails if any destination entry exists.
        result = rename(
            os.fsencode(source),
            os.fsencode(destination),
            0x00000004,
        )
        if result != 0:
            _raise_noreplace_error(
                destination, ctypes.get_errno())
        return

    if system == "Linux":
        library = ctypes.CDLL(None, use_errno=True)
        try:
            rename = library.renameat2
        except AttributeError as error:
            raise CandidateFreezeError(
                "atomic renameat2(RENAME_NOREPLACE) is unavailable on Linux"
            ) from error
        rename.argtypes = [
            ctypes.c_int,
            ctypes.c_char_p,
            ctypes.c_int,
            ctypes.c_char_p,
            ctypes.c_uint,
        ]
        rename.restype = ctypes.c_int
        # AT_FDCWD and linux/fs.h RENAME_NOREPLACE.
        result = rename(
            -100,
            os.fsencode(source),
            -100,
            os.fsencode(destination),
            1,
        )
        if result != 0:
            _raise_noreplace_error(
                destination, ctypes.get_errno())
        return

    if system == "Windows":
        kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
        move = kernel32.MoveFileExW
        move.argtypes = [
            ctypes.c_wchar_p,
            ctypes.c_wchar_p,
            ctypes.c_uint,
        ]
        move.restype = ctypes.c_int
        # Zero flags intentionally omit MOVEFILE_REPLACE_EXISTING.
        if not move(str(source), str(destination), 0):
            windows_error = ctypes.get_last_error()
            if windows_error in {80, 183} or _path_lexists(destination):
                raise CandidateFreezeError(
                    f"candidate output already exists: {destination}")
            raise CandidateFreezeError(
                "atomic candidate publication failed: "
                f"{ctypes.WinError(windows_error)}")
        return

    raise CandidateFreezeError(
        "atomic no-replace directory publication is unsupported on "
        f"{system or 'this platform'}")


def _raise_noreplace_error(
    destination: Path,
    error_number: int,
) -> None:
    if (
        error_number in {errno.EEXIST, errno.ENOTEMPTY}
        or _path_lexists(destination)
    ):
        raise CandidateFreezeError(
            f"candidate output already exists: {destination}")
    if error_number in {errno.ENOSYS, errno.ENOTSUP}:
        raise CandidateFreezeError(
            "atomic no-replace directory publication is unavailable")
    raise CandidateFreezeError(
        "atomic candidate publication failed: "
        f"{os.strerror(error_number)}")


def _absolute_git_path(repo: Path, name: str) -> Path:
    raw = _git_text(
        repo,
        ["rev-parse", "--path-format=absolute", "--git-path", name],
    )
    return Path(raw).absolute()


def _path_state(path: Path) -> tuple[bool, str]:
    return path.exists(), _sha256_file(path) if path.exists() else ""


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


def _git_text(
    repo: Path,
    arguments: Sequence[str],
    *,
    environment: Mapping[str, str] | None = None,
) -> str:
    return os.fsdecode(_run_git(
        repo, arguments, environment=environment
    )).strip()


def _run_git(
    repo: Path,
    arguments: Sequence[str],
    *,
    environment: Mapping[str, str] | None = None,
    input_data: bytes | None = None,
) -> bytes:
    command = ["git", "-C", str(repo), *arguments]
    return _run_command(
        command, environment=environment, input_data=input_data)


def _run_command(
    command: Sequence[str],
    *,
    environment: Mapping[str, str] | None = None,
    input_data: bytes | None = None,
    cwd: Path | None = None,
) -> bytes:
    try:
        completed = subprocess.run(
            list(command),
            input=input_data,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            check=True,
            env=dict(environment) if environment is not None else None,
            cwd=cwd,
        )
    except FileNotFoundError as error:
        raise CandidateFreezeError(
            f"required command is unavailable: {command[0]}") from error
    except subprocess.CalledProcessError as error:
        stderr = error.stderr.decode("utf-8", errors="replace").strip()
        raise CandidateFreezeError(
            f"command failed ({' '.join(command)}): {stderr}") from error
    return completed.stdout


def _parse_named_path(value: str) -> tuple[str, Path]:
    if "=" in value:
        name, raw_path = value.split("=", 1)
    else:
        raw_path = value
        name = Path(raw_path).name
    if not name or not raw_path:
        raise argparse.ArgumentTypeError(
            "hash input must be NAME=PATH or PATH")
    return name, Path(raw_path)


def _parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description=(
            "Freeze a worktree candidate without changing its real index, "
            "objects, refs, or worktree."
        ))
    subparsers = parser.add_subparsers(dest="command", required=True)
    freeze = subparsers.add_parser("freeze")
    freeze.add_argument("--repo", type=Path, default=Path.cwd())
    freeze.add_argument("--output-dir", type=Path, required=True)
    freeze.add_argument(
        "--tool-lock",
        action="append",
        default=[],
        type=_parse_named_path,
        metavar="NAME=PATH",
    )
    freeze.add_argument(
        "--external-dll",
        action="append",
        default=[],
        type=_parse_named_path,
        metavar="NAME=PATH",
    )
    release = subparsers.add_parser(
        "freeze-release",
        help=(
            "strict ONI Together release freeze with fixed lock, game DLL, "
            "and publicized DLL inputs"
        ),
    )
    release.add_argument("--repo", type=Path, default=Path.cwd())
    release.add_argument("--output-dir", type=Path, required=True)
    release.add_argument("--game-libs", type=Path, required=True)
    release.add_argument(
        "--publicized-assemblies", type=Path, required=True)
    release.add_argument("--dotnet", default="dotnet")
    verify = subparsers.add_parser("verify")
    verify.add_argument("--manifest", type=Path, required=True)
    verify.add_argument("--archive", type=Path)
    return parser


def main(argv: Sequence[str] | None = None) -> int:
    arguments = _parser().parse_args(argv)
    try:
        if arguments.command == "freeze":
            result = freeze_worktree_candidate(
                arguments.repo,
                arguments.output_dir,
                tool_locks=arguments.tool_lock,
                external_dlls=arguments.external_dll,
            )
        elif arguments.command == "freeze-release":
            result = freeze_release_candidate(
                arguments.repo,
                arguments.output_dir,
                game_libs=arguments.game_libs,
                publicized_assemblies=arguments.publicized_assemblies,
                dotnet_command=arguments.dotnet,
            )
        else:
            tree_hash = verify_candidate_archive(
                arguments.manifest, arguments.archive)
            result = {
                "verified": True,
                "treeHash": tree_hash,
                "canonicalIdentity": tree_hash,
            }
    except CandidateFreezeError as error:
        print(json.dumps({
            "ok": False,
            "error": str(error),
        }, sort_keys=True))
        return 1
    print(json.dumps({
        "ok": True,
        **result,
    }, ensure_ascii=True, sort_keys=True, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
