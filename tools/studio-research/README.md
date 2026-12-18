# Studio 0.742 research

The tools in this directory analyze verified 0.742 native images offline.
They do not modify Studio or change authentication, integrity checks, or runtime flags.

## Pinned images

| Image | Build / package | SHA-256 |
| --- | --- | --- |
| Studio | 0.742.0.7421053 / version-9b554450a0fc4e65 | 0DBF33F09B53ED29DC39D8FE95D32DFBB7BE3C05E7446168A8A9F2FBD17907E5 |
| Player, installed and verified | 0.742.0.7421053 / version-cec3ad5889b447cf | 11A30ADA177D15A9EC1C1DC30957B28B46839C9C6407E53BE6138D2F12F6F2FE |

Custom download release IDs identify packages, not engine builds.
Player offsets from https://offsets.imtheo.lol/version-cec3ad5889b447cf/offsets.json
and its `fflags.json` are Player references only. They must not be applied to Studio.
The default dumps at https://offsetfinder.com/ and https://offsets.imtheo.lol/
may describe other builds.

## Evidence collected

`Studio742Inventory` accepts only the exact Studio or Player SHA-256 listed above before reading the PE image.
It maps exception/unwind function ranges and MSVC RTTI to candidate vtables.
The first run found 409,018 function ranges, 182 targeted RTTI types, and 188
candidate vtables. Multiple inheritance, thunks, and duplicate tables require
validation; these counts are not counts of unique public classes or methods.

| Primary candidate vtable | RVA | Candidate entries |
| --- | --- | --- |
| Replicator | 0x91F8420 | 194 |
| ClientReplicator | 0x9200EA0 | 194 |
| ServerReplicator | 0x920FB20 | 214 |
| Peer | 0x9221598 | 80 |
| Server | 0x9219768 | 80 |
| StudioTestService | 0xA9643A8 | 76 |
| StudioTestServiceController | 0x8A155A0 | 4 |

Ghidra 12.2 with JDK 25 successfully produced assembly and C-like decompilation
for ten ServerReplicator overrides and two StudioTestServiceController methods.
Labels identify RTTI-derived table slots, not recovered source names.
For example, slot 76 at RVA 0x5DDED40 compares object identity and an integer
field; slot 78 at 0x5DEB320 clears several containers. These observations do not
establish packet IDs, wire layouts, or complete method semantics.

The pinned API documentation also includes StudioTestService play/run and
multiplayer-test methods, NetworkServer, NetworkPeer, and ServerReplicator.
This supports studying Studio's local server simulation, but does not establish
that the Studio executable is a production RCC replacement.

## Reproducing

Run the inventory project with the verified executable, an output directory,
and optionally the extracted `content/api_docs/en-us.json`. The API docs contain
case-distinct names, so the inventory uses System.Text.Json.

`ghidra/TraceRccMethods.java` takes a TSV of label, start RVA, and exclusive end
RVA plus an output directory. Import the verified PE with Ghidra headless,
`-noanalysis`, and run the script as a post-script. The script disassembles only
the supplied ranges and gives each function a bounded decompilation timeout.

Generated images, project databases, inventories, target TSVs, assembly, and
decompilations are retained in the task workspace under `work/studio742-research`.
No Studio offsets have been written into RCC runtime code. Full Player-to-RCC
join compatibility is still unverified.

## Named network anchors

The next Studio scan found 11 candidate LEA references to eight exact diagnostic
strings, yielding eight containing function ranges. Ghidra successfully
decompiled all eight into `work/studio742-research/decompiled-network-anchors`.
The address references were checked against the generated disassembly.

| Containing function RVA | Diagnostic anchor |
| --- | --- |
| 0x5DE9AC0 | ServerReplicator::sendNetworkSchemaDefinition |
| 0x5E435A0 | NetworkServer:Create |
| 0x5E447B0 | NetworkServer:Destroy |
| 0x5E461F0, 0x5E4D100 | NetworkServer:NewIncomingConnection |
| 0x5E58BA0 | NetworkServer:Start and port/start failure |
| 0x849E9E0, 0x849EAD0 | ServerReplicator::OnReceive error logging |

The last two ranges appear to be error-handling funclets. They do not establish
the main receive-dispatch entry point. The schema routine includes `0x97` in a
diagnostic branch and calls send helpers at 0x5DE7C60 and 0x5DE7D60; this does
not establish the complete schema wire format or all flag-dependent branches.

Another batch produced 12 Server/StudioTestService slot outputs, several sharing
inherited addresses. Do not count them as 12 unique new methods.

The on-disk Player scan finds the targeted API strings, but no exception-defined
function ranges or recovered vtables using this method. The Studio unwind-based
approach therefore does not currently supply Player function boundaries. No
unpacking or runtime integrity changes were performed.

## Client API coverage

`Client742ApiAudit` compares sanitized, version-matched request observations
against evaluated MVC routes and their inline constraints. It excludes the
generic unimplemented fallback and identifies the separately mapped UserHub.
It also extracts static Roblox URL candidates from a strings listing; these
are not proof that an endpoint is called. No credentials or query values belong
in its input/output artifacts.

The local audit reached 77 observed method/host/path combinations. Seven aliases
were added to existing handlers; the remaining unmatched request is
`POST /ads/v2/gma-eligibility-check`. Its contract is still unverified. A route
match does not establish authentication, response-schema or feature correctness.

`Discovery742Check` uses only a loopback listener and ephemeral EF in-memory
database. It verifies anonymous home-feed success, authenticated Continue
isolation, private-game exclusion, invalid metadata input rejection and no-store
headers. It does not exercise PostgreSQL SQL translation or real client login.
