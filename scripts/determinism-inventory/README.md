# Determinism risk inventory

This command reads managed IL without loading or executing the game. It supplements
existing Mono.Cecil contract tests with a reproducible call graph inventory.
Use .NET 8 and run from `publish-duperelay`:

```sh
dotnet run --project scripts/determinism-inventory/DeterminismInventory.csproj -- --self-test
ONI_MANAGED="$HOME/Library/Application Support/Steam/steamapps/common/OxygenNotIncluded/OxygenNotIncluded.app/Contents/Resources/Data/Managed"
dotnet run --project scripts/determinism-inventory/DeterminismInventory.csproj -- \
  /tmp/oni-determinism-inventory.json \
  "$ONI_MANAGED/Assembly-CSharp.dll" \
  "$ONI_MANAGED/Assembly-CSharp-firstpass.dll"
```

Supply additional game/mod assemblies as additional positional arguments when
those assemblies should enter the graph. The command exits with status 2 for
missing arguments; unreadable inputs fail the command rather than yielding an
apparently complete report. Generated reports should live in a run evidence
folder or `/tmp`; no game assemblies or generated build output belong in source
control. The standalone project deliberately disables the parent MSBuild props
and targets so building this tool cannot deploy a mod.

The JSON contains input paths and SHA-256 fingerprints, roots, reachable method
counts, findings with one shortest discovered call path and exact IL offsets,
and unresolved/external/native call boundaries. SHA identifies the scanned input;
a changed SHA alone does not establish a behavior change. Findings are sorted
for repeatable review. Root selection includes `SimEveryTick`, `Sim<number>ms`,
state-machine `Update`, `Tick`, `SimUpdate`, `UpdateState` methods (type/base-name
heuristic), `LateUpdate`, and `RENDER_*`. Inspect the root list after every game
update. This list is an audit aid, not an exhaustive statement of ONI entry points.

Simulation candidates include Unity time getters, Unity random calls, Unity
instance IDs, and HashSet/Dictionary/Hashtable enumeration. Graph edges include
calls, constructors, and delegate function pointers. Virtual/interface calls
include same-signature methods on related supplied types, conservatively. Render
candidates include Transform setters, setters also reached from simulation, and
writes to fields directly read in the simulation graph.

Review each candidate against current Harmony patches and record its disposition
in the project risk register: confirmed risk, already canonicalized (with patch
and test evidence), presentation only, or unresolved. The scanner does not rewrite
IL. Automatic blanket replacement of time/random/collection APIs cannot preserve
behavior without understanding their contracts and is outside this inventory's
claims.

Limitations are also embedded in every report. Reflection, dynamically generated
callbacks, native SimDLL execution, array/alias data flow, externally registered
events, and runtime receiver identity are not fully modeled. Original game IL
still contains calls intercepted by existing patches. Transform candidates do
not prove visibility to simulation. External call boundaries are an explicit
coverage gap, including ordinary framework calls; they are not all defects.
A clean inventory does not prove determinism. Runtime acceptance still requires
both-machine soak evidence: corrections per hour by domain, full resynchronizations
per hour, and whether clients proceed safely after corrections.

The fixture test generates and round-trips a Cecil assembly. It verifies indirect
calls, cycles, delegate reachability, all four source categories, render shared
field/Transform writes, exclusion of unreachable hazards, external boundaries,
real IL offsets, and stable repeated output. It executes no game code.

Implementation references: [Cecil metadata resolution](https://github.com/jbevain/cecil/blob/master/Mono.Cecil/MetadataResolver.cs)
and [Mono.Cecil FAQ](https://github.com/mono/website/blob/gh-pages/docs/tools%2Blibraries/libraries/Mono.Cecil/faq.md).

A scan of the local installed game on 2026-10-14, using exactly the two assemblies
in the command above, completed in approximately 5 seconds after build. Input
SHA-256 values were `9b6e9ef6d1cef9477d20a7cbb70680e892c1218a4ac0ba61d2affc4c3a496095`
(`Assembly-CSharp`) and
`a5e6ecac282327854f203b7f85e7628219ceb5aa05d9a87d23c2f097d2a97397`
(`Assembly-CSharp-firstpass`). It found 218 roots, 36,890 methods conservatively
reachable from simulation, and 36,822 from rendering. The candidates were 176
time reads, 280 random calls, 36 instance ID calls, 617 unordered enumerations,
174 Transform writes, 3,157 shared setters, and 33,067 shared field writes.
There were 158,745 external/no-body boundaries across both graphs.
These large render counts reflect broad conservative graph reachability and
require manual filtering; they do not mean that every candidate causes a desync.
The complete generated JSON was `/tmp/oni-determinism-inventory.json` (about 91 MiB)
and can be reproduced rather than preserved as a source artifact.
