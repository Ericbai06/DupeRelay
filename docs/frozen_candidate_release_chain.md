# Frozen candidate release chain

The release candidate chain is non-committing and fail closed. It does not
deploy a mod, start or stop ONI, create a Workshop package, upload, commit, or
push.

## 1. Freeze the exact worktree

Use the strict release command, not the generic `freeze` library/CLI mode:

```sh
python3 scripts/freeze_worktree_candidate.py freeze-release \
  --repo . \
  --output-dir /absolute/path/to/frozen-source \
  --game-libs "/absolute/path/to/OxygenNotIncluded.../Managed" \
  --publicized-assemblies ./PublicisedAssembly
```

Create a fresh, uniquely named release workspace outside the Git checkout for
every candidate. `frozen-source` must be a new directory in that external
workspace; an ignored directory inside the repository is not acceptable. The
freezer rejects an output path whose lexical or symlink-resolved location is
the captured repository or any directory below it, before it creates the
output. Code using the Python API must keep `temp_root` outside the captured
repository as well.

`freeze-release` requires the fixed three `packages.lock.json` files
(`ONI_Together`, `ONI_Together.HeadlessTests`, `Shared`), every
game DLL referenced by `Directory.Build.props`, and both publicized
`Assembly-CSharp` DLLs. `manifest.json` records their SHA-256 and size under
`releaseInputs` with profile `oni-together-release-v1`. Project lock hashes are
also checked against their bytes inside the canonical Git-tree archive.
`releaseInputs.publicizedProvenance` explicitly records that the prebuilt
publicized DLL bytes are independently hash bound, while their offline
derivation from the normal game DLLs is not claimed to be verified.

The ordinary Python `freeze_worktree_candidate(...)` API remains useful for
generic snapshot tests and may omit release inputs. Such a manifest cannot be
built or packaged as a release candidate.

## 2. Build only the verified archive

```sh
python3 scripts/build_frozen_candidate.py build \
  --freeze-manifest /absolute/path/to/frozen-source/manifest.json \
  --output-dir /absolute/path/to/candidate-build \
  --game-libs "/absolute/path/to/OxygenNotIncluded.../Managed" \
  --publicized-assemblies ./PublicisedAssembly \
  --dotnet dotnet
```

Use another new directory in the same external release workspace for
`candidate-build`; never reuse `frozen-source` or place the build output below
it. If the Python API supplies `temp_root`, give the build its own external
temporary root too. The builder rejects an output or temporary root that is
equal to or below the frozen source-evidence directory, including lexical
paths and symlink-resolved aliases, before creating a target or running a
build command. A recommended per-candidate layout is:

```text
/external/release-workspace/<unique-candidate-id>/
  freeze-temp/
  frozen-source/
  build-temp/
  candidate-build/
```

The builder:

- snapshots `manifest.json`, its digest sidecar, and `candidate.tar` into a
  private temporary input, then verifies only those immutable bytes;
- verifies the archive SHA-256, every blob, and the canonical Git tree before
  any build command;
- verifies and copies all bound game/publicized DLLs into its temporary
  workspace;
- extracts and builds only that archive, in isolated temporary
  `DOTNET_CLI_HOME` and `NUGET_PACKAGES` directories;
- builds Debug and Release with locked restore and
  `DoNotBuildAsMod=true`;
- builds the Release audit tool from the same frozen tree and runs it against
  the exact staged Release DLL;
- passes the isolated, hash-verified `inputs/game-libs` copy as the audit
  `--managed-dir`; the resolver never consumes the caller-owned Steam path or
  a fixture directory after staging;
- records the successful canonical JSON audit result, bound to both the source
  tree and Release DLL SHA-256;
- publishes the verified freeze manifest, digest sidecar, and archive as
  hashed `sourceEvidence`, making the build candidate self-contained for
  hardened freeze re-verification;
- confirms before build, after build, and after audit that no frozen source
  path changed;
- atomically publishes a new output directory and refuses to overwrite one.

ILRepack output is recorded exactly but is not claimed to be byte-reproducible.
Every build therefore creates a new candidate identity.

The Release assembly audit treats embedded resources as two independently
pinned sets. The product set is exactly the nine ONI Together images and
platform bundles declared with `LogicalName` in `ONI_Together.csproj`. The
infrastructure set is exactly:

```text
ILRepack.List
PeterHan.PLib.Core.PLibStrings.fr.po
PeterHan.PLib.Core.PLibStrings.ru.po
PeterHan.PLib.Core.PLibStrings.zh.po
```

These four resources are introduced by the pinned PLib 4.22.0 assembly and the
ILRepack merge. The complete Release DLL must therefore contain exactly 13
embedded resources. A missing or renamed product/infrastructure resource, any
fourteenth resource, or any non-embedded manifest resource fails the audit.
The frozen-candidate verifier and Workshop packager validate this full audit
result schema rather than trusting `success: true`.

The inner Release audit result uses schema version 4. Its
`forbiddenReleaseSymbols` evidence is empty only after an
Ordinal-ignore-case scan of defined/nested/exported types, type and member
references, fields, methods, properties, events, parameters and generic
parameters, resource names, IL strings, constants/defaults, and custom
attribute strings finds no `AgentBridge`, `AgentControl`, or `AgentJoin`
marker. The result also records the exact `dependencyAssemblies`,
`dependencySetDigest`, `mergedDependencyAssemblies`, and
`mergedDependencyClosureDigest` consumed by the candidate. Embedded resources up to 256 KiB are additionally decoded only when
they satisfy bounded UTF-8 or UTF-16 text checks; binary images and bundles
are not treated as text. The outer `releaseAudit` source-tree/tool/DLL binding
remains schema version 1.

## Candidate build manifest interface

The packager must receive an explicit absolute
`CANDIDATE_BUILD_MANIFEST` pointing to
`candidate-build-manifest.json`. There is no `bin/Release` fallback.

Important fields are:

```text
source.treeHash
source.freezeManifestSha256
source.archiveSha256
sourceEvidence.manifest
sourceEvidence.manifestDigest
sourceEvidence.archive
releaseInputs.profile
releaseInputs.projectLocks[]
releaseInputs.gameDlls[]
releaseInputs.publicizedDlls[]
releaseInputs.publicizedProvenance
build.doNotBuildAsMod
build.restoreLockedMode
build.byteReproducibilityClaimed
artifacts.Debug.dll
artifacts.Debug.metadata.modYaml
artifacts.Debug.metadata.modInfoYaml
artifacts.Release.dll
artifacts.Release.metadata.modYaml
artifacts.Release.metadata.modInfoYaml
releaseAudit.sourceTreeHash
releaseAudit.targetReleaseDllSha256
releaseAudit.tool
releaseAudit.result
workshopInputs[]
preview
validationInputs.protocolSource
validationInputs.workshopDescription
```

Each file record has `{path, sha256, size}`; each `workshopInputs` record also
has its exact Workshop-stage `destination`. Paths are relative to the build
manifest directory. The packager must use the Release DLL and Release metadata
from these records and copy only the declared Workshop inputs.

Verify the sidecar, schema, exact fixed input sets, all file hashes/sizes, tree
expectation, Release DLL expectation, embedded source evidence, and frozen
Release audit with:

```sh
python3 scripts/build_frozen_candidate.py verify \
  --manifest "$CANDIDATE_BUILD_MANIFEST" \
  --expect-tree "$EXPECTED_CANDIDATE_TREE" \
  --expect-release-dll-sha256 "$EXPECTED_RELEASE_DLL_SHA256"
```

The build manifest and all artifacts are published together. Its
`candidate-build-manifest.json.sha256` sidecar detects accidental corruption,
but is not an independent trust anchor because it is stored beside the
manifest. Record the builder's returned `manifestSha256`, `treeHash`, and
`releaseDllSha256` outside the candidate directory at build time, review them,
and use those exact values for packaging:

```sh
export CANDIDATE_BUILD_MANIFEST=/absolute/path/to/candidate-build/candidate-build-manifest.json
export EXPECTED_CANDIDATE_BUILD_MANIFEST_SHA256='sha256:<reviewed manifestSha256>'
export EXPECTED_CANDIDATE_TREE='<reviewed treeHash>'
export EXPECTED_RELEASE_DLL_SHA256='sha256:<reviewed releaseDllSha256>'

./scripts/package_workshop.sh
```

The externally pinned manifest SHA-256 is the manifest trust anchor. The tree
and Release DLL pins narrow that identity further, while the verifier
reconstructs and validates the embedded freeze evidence rather than trusting
the build manifest's summary fields alone. Packaging consumes the frozen audit
evidence and never builds or runs HeadlessTests from the live worktree.

Publication is content addressed under `dist/.workshop-versions/`. The two
documented public paths are stable symlinks through one atomically replaced
`dist/.workshop-current` pointer, so a failure or signal can leave either the
old pair or the new pair active, but never a mixed pair. Existing unmanaged
public output paths are refused rather than overwritten.
