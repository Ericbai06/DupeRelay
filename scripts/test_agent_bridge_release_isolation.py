from __future__ import annotations

import os
from pathlib import Path
import re
import subprocess
import unittest

from scripts import build_frozen_candidate as frozen_build


REPO_ROOT = Path(__file__).resolve().parents[1]
PROJECT_FILE = REPO_ROOT / "ONI_Together" / "ONI_Together.csproj"
SOURCE_BOUNDARY = REPO_ROOT / "ONI_Together" / "ProductionSourceBoundary.props"
PACKAGER = REPO_ROOT / "scripts" / "package_workshop.sh"
MARKER_FILE = REPO_ROOT / "scripts" / "release_forbidden_markers.txt"
RELEASE_AUDIT = (
    REPO_ROOT / "ONI_Together.HeadlessTests" / "ReleaseAssemblyAudit.cs"
)
RELEASE_AUDIT_FIXTURES = (
    REPO_ROOT / "ONI_Together.HeadlessTests"
    / "ReleaseAssemblyAuditFixtureTests.cs"
)
PACKAGE_TESTS = REPO_ROOT / "scripts" / "test_package_workshop_transaction.py"

EXPECTED_STAGE_COPIES = [
    ("$RELEASE_DLL", "$STAGING_STAGE/ONI_Together.dll"),
    ("$RELEASE_MOD_YAML", "$STAGING_STAGE/mod.yaml"),
    ("$RELEASE_MOD_INFO_YAML", "$STAGING_STAGE/mod_info.yaml"),
    ("$DE_PO", "$STAGING_STAGE/translations/de.po"),
    ("$DE_MO", "$STAGING_STAGE/translations/de.mo"),
    ("$LICENSE_FILE", "$STAGING_STAGE/LICENSE.md"),
    ("$THIRD_PARTY_FILE", "$STAGING_STAGE/THIRD_PARTY_NOTICES.md"),
]


def _marker_values() -> list[str]:
    payload = MARKER_FILE.read_text(encoding="utf-8-sig")
    return [line.strip() for line in payload.splitlines() if line.strip()]


def _csharp_array_strings(source: str, name: str) -> list[str]:
    match = re.search(
        rf"\b{re.escape(name)}\s*=\s*\[(?P<body>.*?)\];",
        source,
        re.DOTALL,
    )
    if match is None:
        raise AssertionError(f"missing C# array: {name}")
    return re.findall(r'"([^"\\]*)"', match.group("body"))


def _compile_in_debug_group(source: str) -> list[str]:
    match = re.search(
        r"<ItemGroup\s+Condition=\"'\$\(Configuration\)' == 'Debug'\""
        r".*?</ItemGroup>",
        source,
        re.DOTALL | re.IGNORECASE,
    )
    if match is None:
        raise AssertionError("missing Debug-only source group")
    return re.findall(r'<Compile\s+Include="([^"]+)"', match.group(0))


class DebugToolsReleaseIsolationTests(unittest.TestCase):
    def test_release_source_root_is_explicit_and_debug_only(self) -> None:
        source = SOURCE_BOUNDARY.read_text(encoding="utf-8-sig")
        self.assertIn("<EnableDefaultCompileItems>false</", source)
        debug_compiles = _compile_in_debug_group(source)
        self.assertTrue(debug_compiles)
        self.assertTrue(all(path.startswith("DebugTools/") for path in debug_compiles))
        self.assertIn("Condition=\"'$(Configuration)' != 'Debug'", source)
        self.assertIn("StartsWith('DebugTools/')", source)

        production_group = re.search(
            r'<ItemGroup\s+Label="session production source ownership">'
            r".*?</ItemGroup>",
            source,
            re.DOTALL,
        )
        if production_group is None:
            raise AssertionError("missing session production source group")
        self.assertNotIn("DebugTools/", production_group.group(0))

    def test_source_and_artifact_gates_are_distinct_and_fail_closed(self) -> None:
        project = PROJECT_FILE.read_text(encoding="utf-8-sig")
        audit = RELEASE_AUDIT.read_text(encoding="utf-8-sig")

        self.assertIn("ValidateReleaseDebugSourceBoundary", project)
        self.assertIn("ValidateReleaseDebugArtifactManifest", project)
        self.assertIn("release assembly does not exist", audit)
        self.assertIn("release forbidden-marker file is unavailable", audit)
        self.assertIn('args[1] != "--assembly"', audit)
        self.assertIn('args[3] != "--marker-file"', audit)
        self.assertNotIn("bin/Release", PACKAGER.read_text(encoding="utf-8-sig"))
        self.assertNotIn("bin/Debug", PACKAGER.read_text(encoding="utf-8-sig"))

    def test_one_marker_file_is_consumed_by_all_three_physical_gates(self) -> None:
        markers = _marker_values()
        self.assertTrue(markers)
        self.assertEqual(len(markers), len({marker.casefold() for marker in markers}))
        self.assertIn("DebugTools", markers)

        project = PROJECT_FILE.read_text(encoding="utf-8-sig")
        audit = RELEASE_AUDIT.read_text(encoding="utf-8-sig")
        package = PACKAGER.read_text(encoding="utf-8-sig")
        self.assertIn("LoadReleaseForbiddenMarkers", project)
        self.assertIn('ForbiddenTokens="@(_ReleaseForbiddenMarker)"', project)
        self.assertIn("TryReadMarkerSet", audit)
        self.assertIn('args[3] != "--marker-file"', audit)
        self.assertIn("forbiddenMarkerSetSha256", audit)
        self.assertIn("scan_forbidden_debug_markers()", package)
        self.assertIn("PINNED_FORBIDDEN_MARKER_FILE", package)
        self.assertIn(".forbiddenMarkerSetSha256", package)

    def test_release_audit_covers_the_debugtools_root_across_every_binary_surface(
        self,
    ) -> None:
        audit = RELEASE_AUDIT.read_text(encoding="utf-8-sig")
        fixture = RELEASE_AUDIT_FIXTURES.read_text(encoding="utf-8-sig")

        for required in (
            "FindForbiddenStrings",
            "GetTypeReferences()",
            "GetMemberReferences()",
            "ScanEmbeddedResource",
            "ScanAssemblyBytes",
            "File.ReadAllBytes(path)",
            "ContainsAsciiIgnoreCase",
            "ContainsUtf16IgnoreCase",
            ".TrimStart('\\uFEFF')",
        ):
            self.assertIn(required, audit)
        for required in (
            "GenericTypeMarkerIsRejected",
            "GenericMemberMarkerIsRejected",
            "GenericStringMarkerIsRejected",
            "GenericResourceMarkerIsRejected",
            'GenericDebugToolsMarker = "DebugTools"',
        ):
            self.assertIn(required, fixture)

        self.assertIn("DebugTools", _marker_values())
        self.assertNotIn("AgentBridge", audit)

    def test_release_audit_schema_is_identical_across_consumers(self) -> None:
        fixture_source = RELEASE_AUDIT_FIXTURES.read_text(
            encoding="utf-8-sig")
        fixture_keys = set(_csharp_array_strings(
            fixture_source, "ExpectedResultKeys"))
        builder_keys = set(frozen_build.valid_release_audit_result())
        self.assertEqual(fixture_keys, builder_keys)

        package = PACKAGER.read_text(encoding="utf-8-sig")
        exact_keys = re.search(
            r"exact_keys\(\[(?P<body>.*?)\]\)\s*"
            r"and \.schemaVersion == 4",
            package,
            re.DOTALL,
        )
        if exact_keys is None:
            raise AssertionError("missing packager audit key contract")
        package_keys = set(re.findall(
            r'"([^"\\]+)"', exact_keys.group("body")))
        self.assertEqual(fixture_keys, package_keys)

        audit = RELEASE_AUDIT.read_text(encoding="utf-8-sig")
        self.assertIn("ResultSchemaVersion = 4", audit)
        protocol = frozen_build.RELEASE_AUDIT_REQUIRED_PROTOCOL_VERSION
        self.assertIn(f"RequiredProtocolVersion = {protocol}", audit)
        self.assertIn(f".protocolVersion == {protocol}", package)
        self.assertIn(f".requiredProtocolVersion == {protocol}", package)
        self.assertIn("forbiddenMarkerSetSha256", audit)

    def test_workshop_packager_is_frozen_candidate_only_and_scans_stage_bytes(self) -> None:
        script = PACKAGER.read_text(encoding="utf-8-sig")
        for variable in (
            "CANDIDATE_BUILD_MANIFEST",
            "EXPECTED_CANDIDATE_BUILD_MANIFEST_SHA256",
            "EXPECTED_CANDIDATE_TREE",
            "EXPECTED_RELEASE_DLL_SHA256",
        ):
            self.assertIn(f': "${{{variable}:?', script)
        self.assertIn('PINNED_FORBIDDEN_MARKER_FILE="$PACKAGE_TEMP/', script)
        self.assertIn('"$STAGING_STAGE"', script)
        self.assertIn('"$PINNED_WORKSHOP_DESCRIPTION"', script)
        self.assertIn('"$PINNED_WORKSHOP_CHANGELOG"', script)
        for encoding in ("ascii", "utf-8", "utf-16-le", "utf-16-be"):
            self.assertIn(f'"{encoding}"', script)

        copy_pattern = re.compile(r'^\s*cp\s+"([^"]+)"\s+"([^"]+)"\s*$')
        copies: list[tuple[str, str]] = []
        for line in script.splitlines():
            match = copy_pattern.match(line)
            if match is not None and match.group(2).startswith("$STAGING_STAGE/"):
                copies.append((match.group(1), match.group(2)))
        self.assertEqual(EXPECTED_STAGE_COPIES, copies)
        self.assertNotRegex(script, r"\bcp\s+(?:-[A-Za-z]*R|--recursive)")
        self.assertRegex(script, r"find\s+\"\$STAGING_STAGE\"[^\n]*-name '\*\.pdb'")
        self.assertIn('= 7', script)

        package_tests = PACKAGE_TESTS.read_text(encoding="utf-8-sig")
        self.assertIn("DebugTools", package_tests)
        self.assertIn("generic-debugtools-stage", package_tests)

    def test_workshop_packager_fails_before_mutation_without_candidate_binding(self) -> None:
        environment = dict(os.environ)
        for variable in (
            "CANDIDATE_BUILD_MANIFEST",
            "EXPECTED_CANDIDATE_BUILD_MANIFEST_SHA256",
            "EXPECTED_CANDIDATE_TREE",
            "EXPECTED_RELEASE_DLL_SHA256",
        ):
            environment.pop(variable, None)
        result = subprocess.run(
            ["sh", str(PACKAGER)],
            cwd=REPO_ROOT,
            env=environment,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
            check=False,
        )
        self.assertNotEqual(0, result.returncode)
        self.assertIn("CANDIDATE_BUILD_MANIFEST", result.stderr)


if __name__ == "__main__":
    unittest.main()
