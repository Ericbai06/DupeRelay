#!/bin/sh
set -eu

ROOT=$(CDPATH= cd "$(dirname "$0")/.." && pwd)
DIST="${PACKAGE_WORKSHOP_DIST:-$ROOT/dist}"
STAGE="$DIST/ONI_Together-workshop"
PREVIEW="$DIST/ONI_Together-workshop-preview.png"
VERSIONS="$DIST/.workshop-versions"
CURRENT_LINK="$DIST/.workshop-current"
LOCK_DIR="$DIST/.workshop-publish.lock"
STAGE_LINK_TARGET=".workshop-current/ONI_Together-workshop"
PREVIEW_LINK_TARGET=".workshop-current/ONI_Together-workshop-preview.png"
BUILD_VERIFIER="$ROOT/scripts/build_frozen_candidate.py"
PYTHON_COMMAND="${PYTHON_COMMAND:-python3}"
JQ_COMMAND="${JQ_COMMAND:-jq}"
PACKAGE_TEMP=
LOCK_TOKEN=
CREATED_STAGE_LINK=false
CREATED_PREVIEW_LINK=false
DESIRED_CURRENT_TARGET=

: "${CANDIDATE_BUILD_MANIFEST:?Set CANDIDATE_BUILD_MANIFEST to the absolute candidate-build-manifest.json path}"
: "${EXPECTED_CANDIDATE_BUILD_MANIFEST_SHA256:?Set EXPECTED_CANDIDATE_BUILD_MANIFEST_SHA256 to the frozen build-manifest SHA-256}"
: "${EXPECTED_CANDIDATE_TREE:?Set EXPECTED_CANDIDATE_TREE to the frozen candidate tree hash}"
: "${EXPECTED_RELEASE_DLL_SHA256:?Set EXPECTED_RELEASE_DLL_SHA256 to the exact Release DLL SHA-256}"

fail()
{
	echo "$*" >&2
	exit 1
}

sha256_file()
{
	"$PYTHON_COMMAND" -c '
import hashlib
import sys

digest = hashlib.sha256()
with open(sys.argv[1], "rb") as source:
    for chunk in iter(lambda: source.read(1024 * 1024), b""):
        digest.update(chunk)
print("sha256:" + digest.hexdigest())
' "$1"
}

assert_sha256()
{
	actual=$(sha256_file "$1")
	test "$actual" = "$2" || fail "SHA-256 mismatch: $1"
}

scan_forbidden_debug_markers()
{
	"$PYTHON_COMMAND" - "$@" <<'PY'
from pathlib import Path
import sys

marker_file = Path(sys.argv[1])
try:
    markers = tuple(
        line.strip().lower()
        for line in marker_file.read_text(encoding="utf-8").splitlines()
        if line.strip()
    )
except (OSError, UnicodeDecodeError) as error:
    print(f"Workshop marker file is unavailable: {marker_file}: {error}",
          file=sys.stderr)
    raise SystemExit(1)
if not markers or len(set(markers)) != len(markers):
    print("Workshop marker file is empty or has duplicates", file=sys.stderr)
    raise SystemExit(1)
encodings = ("ascii", "utf-8", "utf-16-le", "utf-16-be")
files = []
for raw_path in sys.argv[2:]:
    path = Path(raw_path)
    if path.is_dir():
        files.extend(
            candidate
            for candidate in path.rglob("*")
            if candidate.is_file() and not candidate.is_symlink()
        )
    elif path.is_file() and not path.is_symlink():
        files.append(path)
    else:
        print(
            f"Workshop scan input is not a regular file/directory: {path}",
            file=sys.stderr,
        )
        raise SystemExit(1)

for path in sorted(files, key=lambda candidate: candidate.as_posix()):
    payload = path.read_bytes().lower()
    for marker in markers:
        for encoding in encodings:
            if marker.encode(encoding) in payload:
                print(
                    "Forbidden Debug-only control marker in "
                    f"{path}: {marker} ({encoding})",
                    file=sys.stderr,
                )
                raise SystemExit(1)
PY
}

cleanup()
{
	cleanup_status=$?
	if ! publish_is_committed; then
		if test "$CREATED_STAGE_LINK" = true &&
			test -L "$STAGE" &&
			test "$(readlink "$STAGE")" = "$STAGE_LINK_TARGET"; then
			rm -f "$STAGE"
		fi
		if test "$CREATED_PREVIEW_LINK" = true &&
			test -L "$PREVIEW" &&
			test "$(readlink "$PREVIEW")" = "$PREVIEW_LINK_TARGET"; then
			rm -f "$PREVIEW"
		fi
	fi
	release_owned_lock || true
	if test -n "${PACKAGE_TEMP:-}" && test -d "$PACKAGE_TEMP"; then
		rm -rf "$PACKAGE_TEMP"
	fi
	return "$cleanup_status"
}

path_exists()
{
	test -e "$1" || test -L "$1"
}

publish_is_committed()
{
	test -n "${DESIRED_CURRENT_TARGET:-}" &&
		test -L "$CURRENT_LINK" &&
		test "$(readlink "$CURRENT_LINK")" = \
			"$DESIRED_CURRENT_TARGET" &&
		test -L "$STAGE" &&
		test "$(readlink "$STAGE")" = "$STAGE_LINK_TARGET" &&
		test -L "$PREVIEW" &&
		test "$(readlink "$PREVIEW")" = "$PREVIEW_LINK_TARGET"
}

signal_exit()
{
	signal_status=$1
	trap - HUP INT TERM
	exit "$signal_status"
}

fault_point()
{
	fault_name=$1
	test "${PACKAGE_WORKSHOP_ALLOW_TEST_FAULTS:-}" = 1 || return 0
	case "${PACKAGE_WORKSHOP_TEST_FAULT_AT:-}" in
		"fail:$fault_name")
			fail "Injected package publication failure: $fault_name"
			;;
		"term:$fault_name")
			kill -TERM "$$"
			;;
	esac
}

atomic_replace()
{
	"$PYTHON_COMMAND" -c '
import os
import sys

os.replace(sys.argv[1], sys.argv[2])
' "$1" "$2"
}

acquire_lock()
{
	"$PYTHON_COMMAND" -c '
import os
import pathlib
import sys

lock = pathlib.Path(sys.argv[1])
token = sys.argv[2]
os.mkdir(lock)
(lock / "owner").write_text(token + "\n", encoding="utf-8")
' "$LOCK_DIR" "$LOCK_TOKEN"
}

release_owned_lock()
{
	test -n "${LOCK_TOKEN:-}" || return 0
	owner_file="$LOCK_DIR/owner"
	test -f "$owner_file" || return 0
	test "$(tr -d '\n' < "$owner_file")" = "$LOCK_TOKEN" || return 0
	rm -f "$owner_file"
	rmdir "$LOCK_DIR" 2>/dev/null || {
		echo "Warning: publish lock requires manual recovery: $LOCK_DIR" >&2
		return 1
	}
}

verify_published_version()
{
	version_root=$1
	version_stage="$version_root/ONI_Together-workshop"
	version_preview="$version_root/ONI_Together-workshop-preview.png"

	test -d "$version_root" && test ! -L "$version_root" ||
		fail "Published Workshop version is not a real directory"
	test "$(find "$version_stage" -type f | wc -l |
		tr -d '[:space:]')" = 10 ||
		fail "Published Workshop version has the wrong stage allowlist"
	test "$(find "$version_root" -type l | wc -l |
		tr -d '[:space:]')" = 0 ||
		fail "Published Workshop version contains unexpected symlinks"
	assert_sha256 "$version_stage/ONI_Together.dll" \
		"$(manifest_value '.artifacts.Release.dll.sha256')"
	assert_sha256 "$version_stage/mod.yaml" \
		"$(manifest_value '.artifacts.Release.metadata.modYaml.sha256')"
	assert_sha256 "$version_stage/mod_info.yaml" \
		"$(manifest_value '.artifacts.Release.metadata.modInfoYaml.sha256')"
	assert_sha256 "$version_stage/assets/windows/oni_mp_ui_assets" \
		"$(workshop_value 'assets/windows/oni_mp_ui_assets' sha256)"
	assert_sha256 "$version_stage/assets/mac/oni_mp_ui_assets" \
		"$(workshop_value 'assets/mac/oni_mp_ui_assets' sha256)"
	assert_sha256 "$version_stage/assets/linux/oni_mp_ui_assets" \
		"$(workshop_value 'assets/linux/oni_mp_ui_assets' sha256)"
	assert_sha256 "$version_stage/translations/de.po" \
		"$(workshop_value 'translations/de.po' sha256)"
	assert_sha256 "$version_stage/translations/de.mo" \
		"$(workshop_value 'translations/de.mo' sha256)"
	assert_sha256 "$version_stage/LICENSE.md" \
		"$(workshop_value 'LICENSE.md' sha256)"
	assert_sha256 "$version_stage/THIRD_PARTY_NOTICES.md" \
		"$(workshop_value 'THIRD_PARTY_NOTICES.md' sha256)"
	test -s "$version_preview" ||
		fail "Published Workshop preview is empty"
	assert_sha256 "$version_preview" "$(manifest_value '.preview.sha256')"
}

publish_outputs()
{
	# The fixed content/preview links are permanent. Only their shared current
	# pointer changes, so an interrupted replace resolves both to old or new.
	version_id=${EXPECTED_CANDIDATE_BUILD_MANIFEST_SHA256#sha256:}
	case "$version_id" in
		????????????????????????????????????????????????????????????????)
			case "$version_id" in
				*[!0-9a-f]*)
					fail "Candidate manifest SHA-256 is not canonical"
					;;
			esac
			;;
		*) fail "Candidate manifest SHA-256 is not canonical" ;;
	esac
	DESIRED_CURRENT_TARGET=".workshop-versions/$version_id"
	version_dir="$VERSIONS/$version_id"
	next_current="$PACKAGE_TEMP/workshop-current.next"

	LOCK_TOKEN="$PACKAGE_TEMP:$$"
	acquire_lock 2>/dev/null ||
		fail "Another Workshop publication is active: $LOCK_DIR"
	fault_point after_lock

	if path_exists "$STAGE"; then
		test -L "$STAGE" &&
			test "$(readlink "$STAGE")" = "$STAGE_LINK_TARGET" ||
			fail "Refusing to replace an unmanaged Workshop stage: $STAGE"
	fi
	if path_exists "$PREVIEW"; then
		test -L "$PREVIEW" &&
			test "$(readlink "$PREVIEW")" = "$PREVIEW_LINK_TARGET" ||
			fail "Refusing to replace an unmanaged Workshop preview: $PREVIEW"
	fi
	if path_exists "$CURRENT_LINK"; then
		test -L "$CURRENT_LINK" ||
			fail "Workshop current pointer is not a symlink"
		current_target=$(readlink "$CURRENT_LINK")
		case "$current_target" in
			.workshop-versions/*) ;;
			*) fail "Workshop current pointer escapes version storage" ;;
		esac
		current_id=${current_target#.workshop-versions/}
		case "$current_id" in
			????????????????????????????????????????????????????????????????)
				case "$current_id" in
					*[!0-9a-f]*)
						fail "Workshop current pointer is malformed"
						;;
				esac
				;;
			*) fail "Workshop current pointer is malformed" ;;
		esac
		test -d "$DIST/$current_target/ONI_Together-workshop" &&
			test -s \
				"$DIST/$current_target/ONI_Together-workshop-preview.png" ||
			fail "Workshop current pointer does not resolve to a complete pair"
	fi

	if path_exists "$VERSIONS"; then
		test -d "$VERSIONS" && test ! -L "$VERSIONS" ||
			fail "Workshop version storage is not a real directory"
	else
		mkdir "$VERSIONS" ||
			fail "Unable to create Workshop version storage"
	fi
	fault_point before_version_publish
	if ! path_exists "$version_dir"; then
		mv "$STAGED_VERSION" "$version_dir" ||
			fail "Unable to publish the content-addressed Workshop version"
	fi
	verify_published_version "$version_dir"
	fault_point after_version_publish

	if ! path_exists "$STAGE"; then
		CREATED_STAGE_LINK=true
		ln -s "$STAGE_LINK_TARGET" "$STAGE" ||
			fail "Unable to create the managed Workshop stage link"
	fi
	fault_point after_stage_link_ready
	if ! path_exists "$PREVIEW"; then
		CREATED_PREVIEW_LINK=true
		ln -s "$PREVIEW_LINK_TARGET" "$PREVIEW" ||
			fail "Unable to create the managed Workshop preview link"
	fi
	fault_point after_preview_link_ready

	ln -s "$DESIRED_CURRENT_TARGET" "$next_current" ||
		fail "Unable to prepare the Workshop current pointer"
	fault_point before_current_switch
	atomic_replace "$next_current" "$CURRENT_LINK" ||
		fail "Unable to atomically switch the Workshop publication"
	fault_point after_current_switch

	verify_published_version "$version_dir"
	test -d "$STAGE" && test -s "$PREVIEW" ||
		fail "Published Workshop paths do not resolve to a complete pair"
	assert_sha256 "$STAGE/ONI_Together.dll" \
		"$EXPECTED_RELEASE_DLL_SHA256"
	assert_sha256 "$PREVIEW" "$(manifest_value '.preview.sha256')"
	fault_point after_publish_verify

	release_owned_lock ||
		fail "Unable to release the Workshop publication lock"
	LOCK_TOKEN=
}

trap cleanup EXIT
trap 'signal_exit 129' HUP
trap 'signal_exit 130' INT
trap 'signal_exit 143' TERM

case "$CANDIDATE_BUILD_MANIFEST" in
	/*) ;;
	*) fail "CANDIDATE_BUILD_MANIFEST must be an absolute path" ;;
esac
case "$DIST" in
	/*) ;;
	*) fail "PACKAGE_WORKSHOP_DIST must be an absolute path" ;;
esac
test "$DIST" != / ||
	fail "Refusing to use the filesystem root as the package output"
test -f "$CANDIDATE_BUILD_MANIFEST" ||
	fail "Candidate build manifest is unavailable"
test -f "$BUILD_VERIFIER" || fail "Candidate build verifier is unavailable"
command -v "$PYTHON_COMMAND" >/dev/null 2>&1 ||
	fail "python command is unavailable: $PYTHON_COMMAND"
command -v "$JQ_COMMAND" >/dev/null 2>&1 ||
	fail "jq command is unavailable: $JQ_COMMAND"

assert_sha256 \
	"$CANDIDATE_BUILD_MANIFEST" \
	"$EXPECTED_CANDIDATE_BUILD_MANIFEST_SHA256"
"$PYTHON_COMMAND" "$BUILD_VERIFIER" verify \
	--manifest "$CANDIDATE_BUILD_MANIFEST" \
	--expect-tree "$EXPECTED_CANDIDATE_TREE" \
	--expect-release-dll-sha256 "$EXPECTED_RELEASE_DLL_SHA256" \
	>/dev/null

CANDIDATE_ROOT=$(CDPATH= cd "$(dirname "$CANDIDATE_BUILD_MANIFEST")" && pwd)
mkdir -p "$DIST"
PACKAGE_TEMP=$(mktemp -d "$DIST/.package-workshop.XXXXXX") ||
	fail "Unable to create a private package staging directory"
PINNED_MANIFEST="$PACKAGE_TEMP/candidate-build-manifest.json"
STAGED_VERSION="$PACKAGE_TEMP/version"
STAGING_STAGE="$STAGED_VERSION/ONI_Together-workshop"
STAGING_PREVIEW="$STAGED_VERSION/ONI_Together-workshop-preview.png"
PINNED_PROTOCOL_SOURCE="$PACKAGE_TEMP/ProtocolCompatibility.cs"
PINNED_WORKSHOP_DESCRIPTION="$PACKAGE_TEMP/description.bbcode"
PINNED_WORKSHOP_CHANGELOG="$PACKAGE_TEMP/changenote.txt"
PINNED_FORBIDDEN_MARKER_FILE="$PACKAGE_TEMP/release_forbidden_markers.txt"
PINNED_RELEASE_AUDIT_RESULT="$PACKAGE_TEMP/release-assembly-audit.json"

# All jq reads use one private, digest-pinned snapshot. Candidate bytes copied
# below are independently checked against this immutable manifest.
cp "$CANDIDATE_BUILD_MANIFEST" "$PINNED_MANIFEST"
assert_sha256 \
	"$PINNED_MANIFEST" \
	"$EXPECTED_CANDIDATE_BUILD_MANIFEST_SHA256"
chmod 400 "$PINNED_MANIFEST"

manifest_value()
{
	"$JQ_COMMAND" -er "$1" "$PINNED_MANIFEST"
}

workshop_value()
{
	destination=$1
	field=$2
	"$JQ_COMMAND" -er \
		--arg destination "$destination" \
		--arg field "$field" \
		'[
			.workshopInputs[]
			| select(.destination == $destination)
		] | if length == 1 then .[0][$field]
			else error("Workshop input is missing/duplicate")
			end' \
		"$PINNED_MANIFEST"
}

candidate_path()
{
	printf '%s/%s\n' "$CANDIDATE_ROOT" "$1"
}

RELEASE_DLL_REL=$(manifest_value '.artifacts.Release.dll.path')
RELEASE_MOD_YAML_REL=$(manifest_value '.artifacts.Release.metadata.modYaml.path')
RELEASE_MOD_INFO_YAML_REL=$(manifest_value '.artifacts.Release.metadata.modInfoYaml.path')
PROTOCOL_SOURCE_REL=$(manifest_value '.validationInputs.protocolSource.path')
WORKSHOP_DESCRIPTION_REL=$(manifest_value '.validationInputs.workshopDescription.path')
WORKSHOP_CHANGELOG_REL=$(manifest_value '.validationInputs.workshopChangenote.path')
FORBIDDEN_MARKER_REL=$(manifest_value '.validationInputs.forbiddenMarkerSet.path')
PREVIEW_SOURCE_REL=$(manifest_value '.preview.path')
RELEASE_AUDIT_RESULT_REL=$(manifest_value '.releaseAudit.result.path')

RELEASE_DLL=$(candidate_path "$RELEASE_DLL_REL")
RELEASE_MOD_YAML=$(candidate_path "$RELEASE_MOD_YAML_REL")
RELEASE_MOD_INFO_YAML=$(candidate_path "$RELEASE_MOD_INFO_YAML_REL")
PROTOCOL_SOURCE=$(candidate_path "$PROTOCOL_SOURCE_REL")
WORKSHOP_DESCRIPTION=$(candidate_path "$WORKSHOP_DESCRIPTION_REL")
WORKSHOP_CHANGELOG=$(candidate_path "$WORKSHOP_CHANGELOG_REL")
FORBIDDEN_MARKER_FILE=$(candidate_path "$FORBIDDEN_MARKER_REL")
PREVIEW_SOURCE=$(candidate_path "$PREVIEW_SOURCE_REL")
RELEASE_AUDIT_RESULT=$(candidate_path "$RELEASE_AUDIT_RESULT_REL")

WINDOWS_ASSET_REL=$(workshop_value 'assets/windows/oni_mp_ui_assets' path)
MAC_ASSET_REL=$(workshop_value 'assets/mac/oni_mp_ui_assets' path)
LINUX_ASSET_REL=$(workshop_value 'assets/linux/oni_mp_ui_assets' path)
DE_PO_REL=$(workshop_value 'translations/de.po' path)
DE_MO_REL=$(workshop_value 'translations/de.mo' path)
LICENSE_REL=$(workshop_value 'LICENSE.md' path)
THIRD_PARTY_REL=$(workshop_value 'THIRD_PARTY_NOTICES.md' path)

WINDOWS_ASSET=$(candidate_path "$WINDOWS_ASSET_REL")
MAC_ASSET=$(candidate_path "$MAC_ASSET_REL")
LINUX_ASSET=$(candidate_path "$LINUX_ASSET_REL")
DE_PO=$(candidate_path "$DE_PO_REL")
DE_MO=$(candidate_path "$DE_MO_REL")
LICENSE_FILE=$(candidate_path "$LICENSE_REL")
THIRD_PARTY_FILE=$(candidate_path "$THIRD_PARTY_REL")

cp "$PROTOCOL_SOURCE" "$PINNED_PROTOCOL_SOURCE"
cp "$WORKSHOP_DESCRIPTION" "$PINNED_WORKSHOP_DESCRIPTION"
cp "$WORKSHOP_CHANGELOG" "$PINNED_WORKSHOP_CHANGELOG"
cp "$FORBIDDEN_MARKER_FILE" "$PINNED_FORBIDDEN_MARKER_FILE"
cp "$RELEASE_AUDIT_RESULT" "$PINNED_RELEASE_AUDIT_RESULT"
assert_sha256 "$PINNED_PROTOCOL_SOURCE" \
	"$(manifest_value '.validationInputs.protocolSource.sha256')"
assert_sha256 "$PINNED_WORKSHOP_DESCRIPTION" \
	"$(manifest_value '.validationInputs.workshopDescription.sha256')"
assert_sha256 "$PINNED_WORKSHOP_CHANGELOG" \
	"$(manifest_value '.validationInputs.workshopChangenote.sha256')"
assert_sha256 "$PINNED_FORBIDDEN_MARKER_FILE" \
	"$(manifest_value '.validationInputs.forbiddenMarkerSet.sha256')"
assert_sha256 "$PINNED_RELEASE_AUDIT_RESULT" \
	"$(manifest_value '.releaseAudit.result.sha256')"
test "$(wc -c < "$PINNED_RELEASE_AUDIT_RESULT" |
	tr -d '[:space:]')" = "$(manifest_value '.releaseAudit.result.size')" ||
	fail "Frozen Release assembly audit result size mismatch"
grep -Eq '^[[:space:]]*public[[:space:]]+const[[:space:]]+int[[:space:]]+Current[[:space:]]*=[[:space:]]*13[[:space:]]*;[[:space:]]*$' \
	"$PINNED_PROTOCOL_SOURCE" || {
	echo "Source protocol gate is not exactly ProtocolCompatibility.Current = 13" >&2
	exit 1
}
grep -Fqx 'Current Stage: Protocol 13 migration, PARTIAL / NO-GO' \
	"$PINNED_WORKSHOP_DESCRIPTION" || {
	echo "Workshop description does not expose Protocol 13 NO-GO status" >&2
	exit 1
}

mkdir -p \
	"$STAGING_STAGE/assets/windows" \
	"$STAGING_STAGE/assets/mac" \
	"$STAGING_STAGE/assets/linux" \
	"$STAGING_STAGE/translations"
cp "$RELEASE_DLL" "$STAGING_STAGE/ONI_Together.dll"
cp "$RELEASE_MOD_YAML" "$STAGING_STAGE/mod.yaml"
cp "$RELEASE_MOD_INFO_YAML" "$STAGING_STAGE/mod_info.yaml"
cp "$WINDOWS_ASSET" "$STAGING_STAGE/assets/windows/oni_mp_ui_assets"
cp "$MAC_ASSET" "$STAGING_STAGE/assets/mac/oni_mp_ui_assets"
cp "$LINUX_ASSET" "$STAGING_STAGE/assets/linux/oni_mp_ui_assets"
cp "$DE_PO" "$STAGING_STAGE/translations/de.po"
cp "$DE_MO" "$STAGING_STAGE/translations/de.mo"
cp "$LICENSE_FILE" "$STAGING_STAGE/LICENSE.md"
cp "$THIRD_PARTY_FILE" "$STAGING_STAGE/THIRD_PARTY_NOTICES.md"
cp "$PREVIEW_SOURCE" "$STAGING_PREVIEW"

# Bind every copied byte to the immutable manifest snapshot, then re-verify the
# original candidate directory before publishing.
assert_sha256 "$STAGING_STAGE/ONI_Together.dll" \
	"$(manifest_value '.artifacts.Release.dll.sha256')"
assert_sha256 "$STAGING_STAGE/mod.yaml" \
	"$(manifest_value '.artifacts.Release.metadata.modYaml.sha256')"
assert_sha256 "$STAGING_STAGE/mod_info.yaml" \
	"$(manifest_value '.artifacts.Release.metadata.modInfoYaml.sha256')"
assert_sha256 "$STAGING_STAGE/assets/windows/oni_mp_ui_assets" \
	"$(workshop_value 'assets/windows/oni_mp_ui_assets' sha256)"
assert_sha256 "$STAGING_STAGE/assets/mac/oni_mp_ui_assets" \
	"$(workshop_value 'assets/mac/oni_mp_ui_assets' sha256)"
assert_sha256 "$STAGING_STAGE/assets/linux/oni_mp_ui_assets" \
	"$(workshop_value 'assets/linux/oni_mp_ui_assets' sha256)"
assert_sha256 "$STAGING_STAGE/translations/de.po" \
	"$(workshop_value 'translations/de.po' sha256)"
assert_sha256 "$STAGING_STAGE/translations/de.mo" \
	"$(workshop_value 'translations/de.mo' sha256)"
assert_sha256 "$STAGING_STAGE/LICENSE.md" \
	"$(workshop_value 'LICENSE.md' sha256)"
assert_sha256 "$STAGING_STAGE/THIRD_PARTY_NOTICES.md" \
	"$(workshop_value 'THIRD_PARTY_NOTICES.md' sha256)"
assert_sha256 "$STAGING_PREVIEW" "$(manifest_value '.preview.sha256')"
assert_sha256 \
	"$CANDIDATE_BUILD_MANIFEST" \
	"$EXPECTED_CANDIDATE_BUILD_MANIFEST_SHA256"
"$PYTHON_COMMAND" "$BUILD_VERIFIER" verify \
	--manifest "$CANDIDATE_BUILD_MANIFEST" \
	--expect-tree "$EXPECTED_CANDIDATE_TREE" \
	--expect-release-dll-sha256 "$EXPECTED_RELEASE_DLL_SHA256" \
	>/dev/null

test "$(find "$STAGING_STAGE" -type f | wc -l | tr -d '[:space:]')" = 10 || {
	echo "Workshop stage does not contain the exact 10-file allowlist" >&2
	find "$STAGING_STAGE" -type f -print | LC_ALL=C sort >&2
	exit 1
}
for platform in windows mac linux; do
	test -s "$STAGING_STAGE/assets/$platform/oni_mp_ui_assets" || {
		echo "Missing $platform asset bundle" >&2
		exit 1
	}
done
grep -qx 'staticID: ONI_Together' "$STAGING_STAGE/mod.yaml"
grep -qx 'minimumSupportedBuild: 744825' "$STAGING_STAGE/mod_info.yaml"
grep -qx 'version: 1.10.0' "$STAGING_STAGE/mod_info.yaml"
grep -qx 'APIVersion: 2' "$STAGING_STAGE/mod_info.yaml"
test "$(od -An -t x1 -N3 "$STAGING_STAGE/mod_info.yaml" |
	tr -d ' ')" != efbbbf
for resource in \
	ONI_Together.mod_mascot.png \
	ONI_Together.oni_together_logo.png \
	ONI_Together.discord.png \
	ONI_Together.playercursor_win.bundle \
	ONI_Together.playercursor_mac.bundle \
	ONI_Together.playercursor_lin.bundle \
	ONI_Together.networkindicators_win.bundle \
	ONI_Together.networkindicators_mac.bundle \
	ONI_Together.networkindicators_lin.bundle; do
	LC_ALL=C strings "$STAGING_STAGE/ONI_Together.dll" |
		grep -Fqx "$resource" || {
		echo "Missing embedded resource: $resource" >&2
		exit 1
	}
done
if find "$STAGING_STAGE" -type f \( -name '*.pdb' -o -name '*.zip' -o \
	-name '*.py' -o -name '*.pyc' \) -print | grep -q .; then
	echo "Workshop stage contains a forbidden file type" >&2
	exit 1
fi
scan_forbidden_debug_markers \
	"$PINNED_FORBIDDEN_MARKER_FILE" \
	"$PINNED_WORKSHOP_DESCRIPTION" \
	"$PINNED_WORKSHOP_CHANGELOG" \
	"$STAGING_STAGE" ||
	fail "Workshop-facing content contains a Debug-only control marker"
test -s "$STAGING_PREVIEW" ||
	fail "Workshop preview is empty"
test "$(wc -c < "$STAGING_PREVIEW")" -lt 1048576 ||
	fail "Workshop preview exceeds the 1 MiB limit"

# The verifier above validates its canonical JSON and tool identity; these
# snapshot checks bind it again to the exact source tree and staged DLL bytes.
test "$(manifest_value '.schemaVersion')" = 4 ||
	fail "Candidate build manifest is not schema v4"
test "$(manifest_value \
	'.sourceEvidence | keys | sort | join(",")')" = \
	"archive,manifest,manifestDigest" ||
	fail "Candidate build manifest lacks exact frozen source evidence"
test "$(manifest_value '.releaseAudit.schemaVersion')" = 1 ||
	fail "Candidate Release assembly audit schema is unsupported"
test "$(manifest_value '.releaseAudit.kind')" = \
	"oni-together-release-assembly-audit" ||
	fail "Candidate Release assembly audit kind is unsupported"
test "$(manifest_value '.releaseAudit.sourceTreeHash')" = \
	"$EXPECTED_CANDIDATE_TREE" ||
	fail "Candidate Release assembly audit targets the wrong source tree"
test "$(manifest_value '.releaseAudit.targetReleaseDllSha256')" = \
	"$EXPECTED_RELEASE_DLL_SHA256" ||
	fail "Candidate Release assembly audit targets the wrong Release DLL"
test "$(manifest_value '.releaseAudit.targetReleaseDllSha256')" = \
	"$(sha256_file "$STAGING_STAGE/ONI_Together.dll")" ||
	fail "Frozen Release audit does not bind the staged DLL bytes"
test "$(manifest_value '.releaseAudit.tool.project')" = \
	"ONI_Together.HeadlessTests/ONI_Together.HeadlessTests.csproj" ||
	fail "Candidate Release audit project identity is invalid"
test "$(manifest_value '.releaseAudit.tool.entrypoint')" = \
	"ONI_Together.HeadlessTests.dll" ||
	fail "Candidate Release audit entrypoint identity is invalid"
"$JQ_COMMAND" -e '
	def exact_keys($expected):
		(keys | sort) == ($expected | sort);
		exact_keys([
			"assemblyVersion",
			"forbiddenMarkerSetSha256",
			"forbiddenReleaseSymbols",
			"forbiddenReleaseTypes",
			"forbiddenStringArtifacts",
			"kind",
			"legacyPacketTypes",
			"missingManifestTypes",
			"nonEmbeddedResources",
			"matchedManifestTypes",
			"protocolVersion",
			"requiredManifestTypes",
			"requiredProtocolVersion",
		"resources",
		"schemaVersion",
		"success",
		"dependencyAssemblies",
		"dependencySetDigest",
		"mergedDependencyAssemblies",
		"mergedDependencyClosureDigest"
	])
	and .schemaVersion == 4
	and .kind == "oni-together-release-assembly-audit-result"
	and .success == true
	and .protocolVersion == 13
	and .requiredProtocolVersion == 13
	and (.forbiddenMarkerSetSha256 | test("^sha256:[0-9a-f]{64}$"))
	and (.assemblyVersion | type) == "string"
	and (.assemblyVersion | length) > 0
	and .requiredManifestTypes == .matchedManifestTypes
	and .missingManifestTypes == []
	and .legacyPacketTypes == []
	and (.resources | type) == "array"
	and .nonEmbeddedResources == []
	and .forbiddenReleaseSymbols == []
	and .forbiddenReleaseTypes == []
	and .forbiddenStringArtifacts == []
' "$PINNED_RELEASE_AUDIT_RESULT" >/dev/null ||
	fail "Frozen Release assembly audit contract is incomplete or failed"
test "$(sha256_file "$PINNED_FORBIDDEN_MARKER_FILE")" = \
	"$($JQ_COMMAND -er '.forbiddenMarkerSetSha256' "$PINNED_RELEASE_AUDIT_RESULT")" ||
	fail "Frozen Release audit uses a different forbidden-marker set"

publish_outputs

echo "Workshop content: $STAGE"
echo "Preview image:    $PREVIEW"
find "$STAGE/" -type f -print | LC_ALL=C sort
sha256_file "$STAGE/ONI_Together.dll"
